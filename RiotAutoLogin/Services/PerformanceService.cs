using RiotAutoLogin.Models;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

internal sealed class PerformanceStore(string directory)
{
    internal static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), BuildChannel.DataDirectoryName, "Performance");
    internal string PathFor(string identity) => Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))) + ".json");
    internal PerformanceHistory Load(string identity)
    {
        string path = PathFor(identity);
        if (!File.Exists(path)) return new();
        using var input = File.OpenRead(path);
        var data = JsonSerializer.Deserialize<PerformanceHistory>(input) ?? throw new IOException("Saved statistics are empty. Restore the history file before syncing.");
        if (data.Games == null || data.Timelines == null || data.Games.Any(p => p.Value == null || p.Key != p.Value.Id || p.Value.Seconds <= 0 ||
            p.Value.Players == null || p.Value.Players.Any(x => x == null) || p.Value.Players.Count(x => x.Id == p.Value.OwnId) != 1) ||
            data.Timelines.Values.Any(t => t == null || t.Lane == null || t.Events == null || t.Frames == null || t.Plays == null ||
                t.Lane.Any(f => f == null) || t.Frames.Any(f => f == null || f.Seconds < 0 || f.Players == null || f.Players.Any(p => p == null)) ||
                t.Plays.Any(p => p == null || p.Seconds < 0 || p.Assists == null)))
            throw new IOException("Saved statistics are invalid. The original file has been retained.");
        return data;
    }
    internal string[]? LoadSelection()
    {
        try { return JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(directory, "selected-accounts.json")))?.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    internal void SaveSelection(IEnumerable<string> identities)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "selected-accounts.json"), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(identities.Distinct(StringComparer.Ordinal).ToArray())); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal void Save(string identity, PerformanceHistory history)
    {
        Directory.CreateDirectory(directory);
        string path = PathFor(identity), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) JsonSerializer.Serialize(output, history);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class PerformanceService(Func<string, string, CancellationToken, Task<JsonElement?>> get, PerformanceStore store)
{
    internal async Task SyncAsync(Account account, PerformanceHistory history, string key, bool older,
        Action<string>? progress, CancellationToken token, int pageSize = 20)
    {
        if (pageSize is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(pageSize));
        token.ThrowIfCancellationRequested();
        if (PublicOpponentRankService.Route(account.Region) is not { } route) throw new InvalidOperationException("Unknown account region.");
        string host = $"https://{route.Cluster}.api.riotgames.com", identity = AnnualCsStore.Identity(account);
        if (history.Puuid.Length == 0)
        {
            var json = await get($"{host}/riot/account/v1/accounts/by-riot-id/{Uri.EscapeDataString(account.GameName.Trim())}/{Uri.EscapeDataString(account.TagLine.Trim())}", key, token).ConfigureAwait(false);
            if (json is not { } player || PerformanceParser.Text(player, "puuid").Length == 0 ||
                !string.Equals(PerformanceParser.Text(player, "gameName"), account.GameName.Trim(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(PerformanceParser.Text(player, "tagLine"), account.TagLine.Trim(), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("This Riot ID could not be resolved.");
            history.Puuid = PerformanceParser.Text(player, "puuid");
        }
        if (!older && history.Synced > DateTimeOffset.UtcNow.AddMinutes(-2)) return;
        if (older && history.EndReached) return;
        if (!older || history.ArchiveUntil <= 0) history.ArchiveUntil = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 120 * 120;
        int offset = older ? history.OlderOffset : 0;
        var page = await get($"{host}/lol/match/v5/matches/by-puuid/{Uri.EscapeDataString(history.Puuid)}/ids?start={offset}&count={pageSize}&endTime={history.ArchiveUntil}", key, token).ConfigureAwait(false);
        if (page is not { ValueKind: JsonValueKind.Array } ids || ids.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String)) throw new InvalidOperationException("Match history is unavailable.");
        string[] names = ids.EnumerateArray().Select(v => v.GetString()!).Distinct().ToArray();
        if (names.Length > pageSize) throw new InvalidOperationException("Match history exceeded the requested batch size.");
        foreach (string id in names)
        {
            token.ThrowIfCancellationRequested();
            if (history.Games.ContainsKey(id)) continue;
            progress?.Invoke($"Importing {id} · {history.Games.Count} games saved. API cooldowns may pause this step.");
            var json = await get($"{host}/lol/match/v5/matches/{Uri.EscapeDataString(id)}", key, token).ConfigureAwait(false);
            if (json is not { } match) throw new InvalidOperationException($"Match {id} is not available yet. Saved progress will resume next time.");
            var parsed = PerformanceParser.Match(match, id, history.Puuid);
            history.Games[id] = parsed;
            try { store.Save(identity, history); }
            catch { history.Games.Remove(id); throw; }
        }
        // Offsets are hints only: Riot's moving list may shift when new games arrive. Immutable match IDs deduplicate overlap.
        var previousOffset = history.OlderOffset; var previousEnd = history.EndReached; var previousSync = history.Synced;
        history.OlderOffset = offset + names.Length;
        history.EndReached = names.Length < pageSize;
        history.Synced = DateTimeOffset.UtcNow;
        try { store.Save(identity, history); }
        catch { history.OlderOffset = previousOffset; history.EndReached = previousEnd; history.Synced = previousSync; throw; }
    }

    // One explicit action for the selected game. Each missing resource is fetched
    // once through the shared cache/budget; revisits are entirely local.
    internal async Task CompleteAnalysisAsync(Account account, PerformanceHistory history, PerformanceMatch match, string key, CancellationToken token)
    {
        var complete = await EnrichMatchAsync(account, history, match, key, token).ConfigureAwait(false);
        await TimelineAsync(account, history, complete, key, token).ConfigureAwait(false);
    }

    internal async Task<PerformanceTimeline> TimelineAsync(Account account, PerformanceHistory history, PerformanceMatch match, string key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (history.Timelines.TryGetValue(match.Id, out var saved) && saved.DetailVersion >= 2) return saved;
        if (PublicOpponentRankService.Route(account.Region) is not { } route) throw new InvalidOperationException("Unknown account region.");
        var json = await get($"https://{route.Cluster}.api.riotgames.com/lol/match/v5/matches/{Uri.EscapeDataString(match.Id)}/timeline", key, token).ConfigureAwait(false);
        if (json is not { } timeline) throw new InvalidOperationException("This timeline is unavailable. Match statistics are still available.");
        var parsed = PerformanceParser.Timeline(timeline, match);
        history.Timelines[match.Id] = parsed;
        try { store.Save(AnnualCsStore.Identity(account), history); }
        catch { if (saved != null) history.Timelines[match.Id] = saved; else history.Timelines.Remove(match.Id); throw; }
        return parsed;
    }

    // Explicit, selected-game enrichment. RiotApiClient checks the persistent raw
    // response cache before reserving budget or doing HTTP. Never fan out a scan.
    internal async Task<PerformanceMatch> EnrichMatchAsync(Account account, PerformanceHistory history, PerformanceMatch match, string key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (match.DetailVersion >= 2) return match;
        if (PublicOpponentRankService.Route(account.Region) is not { } route || string.IsNullOrEmpty(history.Puuid))
            throw new InvalidOperationException("Resolve this account by syncing history first.");
        var json = await get($"https://{route.Cluster}.api.riotgames.com/lol/match/v5/matches/{Uri.EscapeDataString(match.Id)}", key, token).ConfigureAwait(false);
        if (json is not { } detail) throw new InvalidOperationException("Match detail is unavailable. The saved game is retained.");
        var parsed = PerformanceParser.Match(detail, match.Id, history.Puuid);
        history.Games[match.Id] = parsed;
        try { store.Save(AnnualCsStore.Identity(account), history); }
        catch { history.Games[match.Id] = match; throw; }
        return parsed;
    }
}
