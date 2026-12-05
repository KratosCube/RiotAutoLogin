using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace RiotAutoLogin.Services;

internal static class ThumbnailDecoder
{
    internal static BitmapImage Read(string path, int maximumPixels)
    {
        int size = Math.Clamp(maximumPixels, 128, 1024);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];int width = frame.PixelWidth, height = frame.PixelHeight;
        input.Position = 0;
        var image = new BitmapImage();image.BeginInit();image.CacheOption = BitmapCacheOption.OnLoad;
        // Set only one dimension to retain aspect ratio, bounding tall photos too.
        if (Math.Max(width, height) > size)
        {
            if (width >= height) image.DecodePixelWidth = size;
            else image.DecodePixelHeight = size;
        }
        image.StreamSource = input;image.EndInit();image.Freeze();return image;
    }
}
