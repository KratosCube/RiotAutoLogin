using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RiotAutoLogin.Services;

internal sealed record AccountArtworkRequest(string Identity, string AvatarPath);
internal sealed record AccountArtwork(ImageSource? Image, string Caption, string Description);

internal static class AccountArtworkAssets
{
    private static readonly SemaphoreSlim Reads = new(1, 1);
    private static readonly object Sync = new();
    private static readonly Dictionary<AccountArtworkRequest, (string Stamp, DateTime Until, Task<AccountArtwork> Work)> Cache = new();
    internal static Task<AccountArtwork> GetAsync(AccountArtworkRequest request) => GetAsync(request, PerformanceStore.DefaultDirectory);
    internal static Task<AccountArtwork> GetAsync(AccountArtworkRequest request, string directory) => Task.Run(async () =>
    {
        string path = new PerformanceStore(directory).PathFor(request.Identity);
        string stamp = path + "/" + Stamp(path) + "/" + Stamp(request.AvatarPath);
        Task<AccountArtwork> work;
        lock (Sync)
        {
            if (Cache.TryGetValue(request, out var saved) && saved.Stamp == stamp && saved.Until > DateTime.UtcNow) work = saved.Work;
            else
            {
                while (Cache.Count >= 8) Cache.Remove(Cache.Keys.First());
                work = LoadAsync(request, path);
                Cache[request] = (stamp, DateTime.UtcNow.AddMinutes(5), work);
            }
        }
        var artwork = await work.ConfigureAwait(false);
        if (artwork.Image != null)
            lock (Sync)
                if (Cache.TryGetValue(request, out var saved) && ReferenceEquals(saved.Work, work))
                    Cache[request] = (saved.Stamp, DateTime.MaxValue, work);
        return artwork;
    });
    private static string Stamp(string path)
    {
        try { var file = new FileInfo(path); return file.Exists ? file.Length + ":" + file.LastWriteTimeUtc.Ticks : "missing"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return "unavailable"; }
    }
    private static async Task<AccountArtwork> LoadAsync(AccountArtworkRequest request, string historyPath)
    {
        AccountArtworkProfile? profile = null;
        await Reads.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(request.AvatarPath))
            {
                var custom = ReadAvatar(request.AvatarPath);
                if (custom != null) return new(custom, "", "Your account image");
            }
            // Read only a projection, never instantiate the much larger timelines.
            if (File.Exists(historyPath))
            {
                using var input = new FileStream(historyPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (input.Length <= 128L * 1024 * 1024) profile = JsonSerializer.Deserialize<AccountArtworkHistory>(input)?.MostPlayed();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { }
        finally { Reads.Release(); }
        if (profile == null) return new(null, "", "");
        var image = await ChampionPortraitAssets.GetSplashAsync(profile.Champion).ConfigureAwait(false);
        return new(image, image == null ? "" : profile.Champion,
            $"Most played in saved Analytics history: {profile.Champion} · {profile.Games} of {profile.SavedGames} games. Classic artwork; skin usage is not recorded in match history.");
    }
    internal static BitmapImage? ReadAvatar(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            var image = new BitmapImage();image.BeginInit();image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 768;image.StreamSource = input;image.EndInit();image.Freeze();return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or FileFormatException) { return null; }
    }
}
