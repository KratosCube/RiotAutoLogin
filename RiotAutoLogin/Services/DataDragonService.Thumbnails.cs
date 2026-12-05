using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace RiotAutoLogin.Services;

public static partial class DataDragonService
{
    private static readonly object ThumbnailSync = new();
    private static readonly SemaphoreSlim ThumbnailLoads = new(2, 2);
    private static readonly Dictionary<(string Directory, string Url, int Size), (DateTime Until, Task<BitmapImage?> Work)> Thumbnails = new();
    internal static Task<BitmapImage?> DownloadThumbnailAsync(string url, int maximumPixels) => DownloadThumbnailAsync(url, maximumPixels, _cacheFolderPath);
    internal static async Task<BitmapImage?> DownloadThumbnailAsync(string url, int maximumPixels, string directory)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var key = (Directory: directory, Url: url, Size: Math.Clamp(maximumPixels, 128, 1024));
        Task<BitmapImage?> work;
        lock (ThumbnailSync)
        {
            if (Thumbnails.TryGetValue(key, out var saved) && saved.Until > DateTime.UtcNow) work = saved.Work;
            else
            {
                while (Thumbnails.Count >= 24) Thumbnails.Remove(Thumbnails.Keys.First());
                work = Task.Run(() => LoadThumbnailAsync(key.Url, key.Size, key.Directory));
                Thumbnails[key] = (DateTime.UtcNow.AddMinutes(5), work);
            }
        }
        var image = await work.ConfigureAwait(false);
        if (image != null)
            lock (ThumbnailSync)
                if (Thumbnails.TryGetValue(key, out var saved) && ReferenceEquals(saved.Work, work))
                    Thumbnails[key] = (DateTime.MaxValue, work);
        return image;
    }
    private static async Task<BitmapImage?> LoadThumbnailAsync(string url, int size, string directory)
    {
        await ThumbnailLoads.WaitAsync().ConfigureAwait(false);
        string? temporary = null;
        try
        {
            string path = Path.Combine(directory, GetCacheFileName(url));
            if (File.Exists(path))
            {
                try { return ThumbnailDecoder.Read(path, size); }
                catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or FileFormatException) { }
            }
            // Same encoded disk cache as full portraits, without retaining a full splash bitmap.
            byte[] bytes = await _httpClient.GetByteArrayAsync(url).ConfigureAwait(false);
            if (bytes.Length > 16 * 1024 * 1024) return null;
            Directory.CreateDirectory(directory);temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(temporary, bytes).ConfigureAwait(false);File.Move(temporary, path, true);
            return ThumbnailDecoder.Read(path, size);
        }
        catch (Exception ex) { Debug.WriteLine("Account artwork unavailable: " + ex.Message);return null; }
        finally
        {
            if (temporary != null) try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            ThumbnailLoads.Release();
        }
    }
}
