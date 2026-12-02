using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace RiotAutoLogin.Services;

internal static class PerformanceIconAssets
{
    private static readonly SemaphoreSlim Downloads = new(4);
    private static readonly object Sync = new();
    private static readonly Dictionary<(string Patch, string Kind, int Id), (DateTime Retry, Task<ImageSource?> Task)> Pending = new();
    internal static Task<ImageSource?> GetAsync(string patch, string kind, int id)
    {
        if (id <= 0 || kind is not ("item" or "rune" or "spell")) return Task.FromResult<ImageSource?>(null);
        var key = (patch, kind, id);
        lock (Sync)
        {
            if (Pending.TryGetValue(key, out var saved) && saved.Retry > DateTime.UtcNow) return saved.Task;
            var task = LoadAsync(patch, kind, id); Pending[key] = (DateTime.UtcNow.AddMinutes(5), task); return task;
        }
    }
    private static async Task<ImageSource?> LoadAsync(string patch, string kind, int id)
    {
        var catalog = await PerformanceAssets.NamesAsync(patch).ConfigureAwait(false);
        if (!catalog.TryGetValue($"icon:{kind}:{id}", out string? url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.Host != "ddragon.leagueoflegends.com" || !uri.AbsolutePath.StartsWith("/cdn/", StringComparison.Ordinal)) return null;
        await Downloads.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => DataDragonService.DownloadImageAsync(url)).ConfigureAwait(false); }
        finally { Downloads.Release(); }
    }
}
