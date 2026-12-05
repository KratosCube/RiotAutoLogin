using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace RiotAutoLogin.Services;

// Cosmetic CDN assets only: no Riot API key, match requests or account prefetch.
internal static class ChampionPortraitAssets
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim Downloads = new(4), CatalogGate = new(1);
    private static readonly object Sync = new();
    private static readonly Dictionary<string, (DateTime Retry, Task<ImageSource?> Task)> Images = new();
    private static Dictionary<string, string> _catalog = new();
    private static string _version = "";
    private static DateTime _nextCatalog;
    private static bool _diskRead;
    private sealed record SavedCatalog(string Version, Dictionary<string, string> Images);
    private static string CatalogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), BuildChannel.DataDirectoryName, "PerformanceAssets", "champion-portraits.json");
    private static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    internal static Task<ImageSource?> GetAsync(string champion)
    {
        string key = Key(champion);
        if (key.Length == 0) return Task.FromResult<ImageSource?>(null);
        lock (Sync)
        {
            if (Images.TryGetValue(key, out var saved) && saved.Retry > DateTime.UtcNow) return saved.Task;
            var task = LoadAsync(key);
            Images[key] = (DateTime.UtcNow.AddMinutes(5), task);
            return task;
        }
    }
    internal static Task<ImageSource?> GetSplashAsync(string champion)
    {
        string key = Key(champion);
        if (key.Length == 0) return Task.FromResult<ImageSource?>(null);
        lock (Sync)
        {
            string cacheKey = "splash/" + key;
            if (Images.TryGetValue(cacheKey, out var saved) && saved.Retry > DateTime.UtcNow) return saved.Task;
            var task = LoadAsync(key, true);
            Images[cacheKey] = (DateTime.UtcNow.AddMinutes(5), task);
            return task;
        }
    }
    private static async Task<ImageSource?> LoadAsync(string key, bool splash = false)
    {
        await Downloads.WaitAsync().ConfigureAwait(false);
        try
        {
            var (version, catalog) = await CatalogAsync().ConfigureAwait(false);
            if (!catalog.TryGetValue(key, out var file)) return null;
            // Reuse the app's persistent image cache and frozen in-memory bitmaps.
            string url = splash
                ? $"https://ddragon.leagueoflegends.com/cdn/img/champion/splash/{Path.GetFileNameWithoutExtension(file)}_0.jpg"
                : $"https://ddragon.leagueoflegends.com/cdn/{version}/img/champion/{file}";
            return await DataDragonService.DownloadImageAsync(url).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
        { return null; }
        finally { Downloads.Release(); }
    }
    private static bool SafeFile(string file) => !string.IsNullOrEmpty(file) && file.EndsWith(".png", StringComparison.Ordinal) && !file.Contains("..", StringComparison.Ordinal) && file.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.');
    private static async Task<(string Version, Dictionary<string, string> Catalog)> CatalogAsync()
    {
        await CatalogGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_diskRead)
            {
                _diskRead = true;
                try
                {
                    var saved = JsonSerializer.Deserialize<SavedCatalog>(await File.ReadAllTextAsync(CatalogPath).ConfigureAwait(false));
                    if (saved != null && !string.IsNullOrEmpty(saved.Version) && saved.Version.All(c => char.IsAsciiDigit(c) || c == '.') && saved.Images != null)
                    { _version = saved.Version; _catalog = saved.Images.Where(p => SafeFile(p.Value)).ToDictionary(p => p.Key, p => p.Value); if (_catalog.Count > 0) _nextCatalog = DateTime.UtcNow.AddHours(1); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            }
            if (_nextCatalog > DateTime.UtcNow) return (_version, _catalog);
            string version = await DataDragonService.GetLatestVersionAsync().ConfigureAwait(false);
            if (version == _version && _catalog.Count > 0) { _nextCatalog = DateTime.UtcNow.AddHours(1); return (_version, _catalog); }
            _nextCatalog = DateTime.UtcNow.AddMinutes(5);
            using var json = JsonDocument.Parse(await Http.GetStringAsync($"https://ddragon.leagueoflegends.com/cdn/{version}/data/en_US/champion.json").ConfigureAwait(false));
            var catalog = new Dictionary<string, string>();
            foreach (var champion in json.RootElement.GetProperty("data").EnumerateObject())
            {
                string file = champion.Value.GetProperty("image").GetProperty("full").GetString() ?? "";
                if (!SafeFile(file)) continue;
                catalog[Key(champion.Name)] = file;
                catalog[Key(champion.Value.GetProperty("name").GetString() ?? champion.Name)] = file;
            }
            _version = version; _catalog = catalog; _nextCatalog = DateTime.UtcNow.AddHours(1);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CatalogPath)!);
                string temp = CatalogPath + ".tmp";
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new SavedCatalog(version, catalog))).ConfigureAwait(false);
                File.Move(temp, CatalogPath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return (_version, _catalog);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException)
        { _nextCatalog = DateTime.UtcNow.AddMinutes(5); return (_version, _catalog); }
        finally { CatalogGate.Release(); }
    }
}
