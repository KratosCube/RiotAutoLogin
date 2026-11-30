using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

internal sealed class RiotApiException(HttpStatusCode status) : HttpRequestException(
    status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Riot API key is invalid or expired. Update it in Settings.",
        HttpStatusCode.TooManyRequests => "Riot API limit reached. Refresh will resume after the server's cooldown.",
        _ => $"Riot API is unavailable (HTTP {(int)status}). Saved statistics are retained."
    }, null, status);

// Shared by own-rank and opponent lookups. Credentials are sent only to Riot hosts.
internal sealed class RiotApiClient(HttpClient http, Func<DateTimeOffset>? clock = null,
    Func<TimeSpan, CancellationToken, Task>? delay = null, RiotResponseCache? cache = null, RiotProcessBudget? processBudget = null)
{
    internal static RiotApiClient Shared { get; } = new(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(20) }, cache: new RiotResponseCache(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), BuildChannel.DataDirectoryName, "RiotResponses")),
        processBudget: new RiotProcessBudget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiotAutoLogin-ApiBudget")));
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<(string Key, string Host), Budget> _budgets = new();
    private readonly Dictionary<string, DateTimeOffset> _rejectedKeys = new();
    private readonly Dictionary<string, List<ServerWindow>> _serverWindows = new();
    private sealed class ServerWindow
    {
        internal int Limit, Count;
        internal double Seconds;
        internal DateTimeOffset Reset;
    }
    private sealed class Budget
    {
        internal readonly Queue<DateTimeOffset> Calls = new();
        internal DateTimeOffset ResumeAt;
    }

    internal static string KeyId(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    internal async Task<JsonElement?> GetAsync(string url, string key, CancellationToken token = default)
    {
        var uri = new Uri(url);
        if (uri.Scheme != "https" || !uri.Host.EndsWith(".api.riotgames.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("A Riot API host and API key are required.");
        string keyId = KeyId(key);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (cache != null && await Task.Run(() => cache.Read(uri, _clock()), token).ConfigureAwait(false) is { } cached) return cached;
            if (_rejectedKeys.TryGetValue(keyId, out var until) && until > _clock())
                throw new RiotApiException(HttpStatusCode.Forbidden);
            if (!_budgets.TryGetValue((keyId, uri.Host), out var budget))
            {
                if (_budgets.Count >= 100) _budgets.Clear();
                _budgets[(keyId, uri.Host)] = budget = new();
            }
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var now = _clock();
                while (budget.Calls.TryPeek(out var first) && now - first >= TimeSpan.FromSeconds(121))
                    budget.Calls.Dequeue();
                // Leave headroom below the default 20/s and 100/2min application limits.
                var resume = budget.ResumeAt;
                if (budget.Calls.Count >= 90) resume = Max(resume, budget.Calls.Peek().AddSeconds(121));
                var shortWindow = budget.Calls.Where(t => now - t < TimeSpan.FromSeconds(1.1)).ToArray();
                if (shortWindow.Length >= 15) resume = Max(resume, shortWindow[0].AddSeconds(1.1));
                foreach (string scope in Scopes(keyId, uri))
                    if (_serverWindows.TryGetValue(scope, out var windows))
                        foreach (var window in windows)
                            if (window.Reset > now && window.Count >= window.Limit) resume = Max(resume, window.Reset);
                if (resume <= now)
                {
                    TimeSpan sharedWait = processBudget == null ? TimeSpan.Zero : await processBudget.ReserveAsync(keyId, now, token).ConfigureAwait(false);
                    if (sharedWait <= TimeSpan.Zero) break;
                    resume = now + sharedWait;
                }
                await _delay(resume - now, token).ConfigureAwait(false);
            }
            budget.Calls.Enqueue(_clock());
            foreach (string scope in Scopes(keyId, uri))
                if (_serverWindows.TryGetValue(scope, out var windows))
                    foreach (var window in windows)
                    {
                        if (window.Reset <= _clock()) { window.Count = 0; window.Reset = _clock().AddSeconds(window.Seconds); }
                        window.Count++;
                    }
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("X-Riot-Token", key);
            using var response = await http.SendAsync(request, token).ConfigureAwait(false);
            ObserveLimits(response, keyId, uri);
            if (processBudget != null)
                foreach (string scope in Scopes(keyId, uri))
                    if (_serverWindows.TryGetValue(scope, out var observed))
                        foreach (var window in observed)
                            if (window.Count >= window.Limit) await processBudget.PauseAsync(keyId, window.Reset, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                budget.ResumeAt = Max(budget.ResumeAt, Max(_clock().AddSeconds(1), retry?.Date ?? _clock().Add(retry?.Delta ?? TimeSpan.FromMinutes(2))));
                if (processBudget != null) await processBudget.PauseAsync(keyId, budget.ResumeAt, token).ConfigureAwait(false);
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                if (_rejectedKeys.Count >= 100) _rejectedKeys.Clear();
                _rejectedKeys[keyId] = _clock().AddMinutes(5);
                if (processBudget != null) await processBudget.PauseAsync(keyId, _clock().AddMinutes(5), token).ConfigureAwait(false);
            }
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode) throw new RiotApiException(response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            var value = json.RootElement.Clone(); cache?.Save(uri, value); return value;
        }
        finally { _gate.Release(); }
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static string[] Scopes(string keyId, Uri uri)
    {
        string path = uri.AbsolutePath;
        string method = path.StartsWith("/lol/match/v5/") ? path.EndsWith("/timeline") ? "timeline" : path.EndsWith("/ids") ? "match-list" : "match-detail"
            : string.Join("/", path.Split('/').Take(6));
        return new[] { keyId + "/" + uri.Host, keyId + "/" + uri.Host + "/" + method };
    }
    private void ObserveLimits(HttpResponseMessage response, string keyId, Uri uri)
    {
        var scopes = Scopes(keyId, uri);
        for (int i = 0; i < 2; i++)
        {
            string prefix = i == 0 ? "X-App-Rate-Limit" : "X-Method-Rate-Limit";
            if (!response.Headers.TryGetValues(prefix, out var limits)) continue;
            var counts = response.Headers.TryGetValues(prefix + "-Count", out var c) ? Parse(string.Join(",", c)) : new Dictionary<double, int>();
            var old = _serverWindows.TryGetValue(scopes[i], out var previous) ? previous : new List<ServerWindow>();
            _serverWindows[scopes[i]] = Parse(string.Join(",", limits)).Select(pair =>
            {
                var existing = old.FirstOrDefault(w => w.Seconds == pair.Key);
                int count = counts.TryGetValue(pair.Key, out int reported) ? reported : existing?.Count ?? 1;
                return new ServerWindow { Limit = Math.Max(1, pair.Value), Seconds = pair.Key, Count = count,
                    Reset = existing != null && existing.Reset > _clock() && count >= existing.Count ? existing.Reset : _clock().AddSeconds(pair.Key + .1) };
            }).ToList();
        }
    }
    private static Dictionary<double, int> Parse(string header)
    {
        var result = new Dictionary<double, int>();
        foreach (string entry in header.Split(','))
        {
            string[] parts = entry.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[0], out int count) && count >= 0 && double.TryParse(parts[1], NumberStyles.Float,
                CultureInfo.InvariantCulture, out double seconds) && double.IsFinite(seconds) && seconds > 0) result[seconds] = count;
        }
        return result;
    }
}
