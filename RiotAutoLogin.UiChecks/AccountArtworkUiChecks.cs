using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;

internal static class AccountArtworkUiChecks
{
    private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    internal static void Run()
    {
        var originalLoader = AccountCardArtwork.LoadArtwork;
        var first = new TaskCompletionSource<AccountArtwork>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<AccountArtwork>(TaskCreationOptions.RunContinuationsAsynchronously);
        var red = Image(Colors.Red);var blue = Image(Colors.Blue);
        AccountCardArtwork.LoadArtwork = request => request.Identity.Contains("FIRST", StringComparison.Ordinal) ? first.Task : second.Task;
        var a = new Account { GameName = "First", TagLine = "TEST", Region = "euw1" };
        var b = new Account { GameName = "Second", TagLine = "TEST", Region = "eun1" };
        var art = new AccountCardArtwork { DataContext = a };
        var host = new Window { Width = 420, Height = 260, Content = art, ShowInTaskbar = false };
        string directory = Path.Combine(Path.GetTempPath(), "account-art-" + Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            host.Show();host.UpdateLayout();Pump();art.DataContext = b;Pump();
            second.SetResult(new(blue, "Lux", "Second account"));
            Until(() => ReferenceEquals(art.ArtworkImage, blue));int completed = art.CompletedRequests;
            first.SetResult(new(red, "Ahri", "Old account"));Until(() => art.CompletedRequests > completed);
            Check(ReferenceEquals(art.ArtworkImage, blue) && art.Caption == "Lux", "A slow old request must not overwrite another account's illustration or caption.");
            b.Region = "euw1";Check(art.ArtworkImage == null && art.Caption.Length == 0, "An identity change clears the old account artwork immediately.");
            string path = Path.Combine(directory, "avatar.png");SaveImage(path, Colors.Red, 1600);
            var request = new AccountArtworkRequest("euw1/fixture#" + Guid.NewGuid().ToString("N"), path);
            var jobs = Enumerable.Range(0, 4).Select(_ => AccountArtworkAssets.GetAsync(request, directory)).ToArray();
            Until(() => jobs.All(t => t.IsCompleted));var image = jobs[0].GetAwaiter().GetResult().Image;
            Check(image is BitmapSource { IsFrozen: true, PixelWidth: 768 } && jobs.All(t => ReferenceEquals(t.Result.Image, image)), "Concurrent cards must reuse the bounded frozen custom-image decode.");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            SaveImage(path, Colors.Blue, 1000);File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
            var updated = AccountArtworkAssets.GetAsync(request, directory);Until(() => updated.IsCompleted);
            Check(updated.Result.Image != null && !ReferenceEquals(image, updated.Result.Image), "Replacing a custom image must invalidate its file-stamped cache.");
            var missing = AccountArtworkAssets.GetAsync(new(request.Identity, Path.Combine(directory, "missing.png")), directory);Until(() => missing.IsCompleted);
            Check(missing.Result.Image == null && missing.Result.Caption.Length == 0, "Missing custom images and history must retain the clean fallback without a fabricated favourite.");
            foreach (double scale in new[] { 1d, 1.25, 1.5, 2d })
            {
                var bitmap = new RenderTargetBitmap((int)(art.ActualWidth * scale), (int)(art.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);bitmap.Render(art);
                var pixel = new byte[4];bitmap.CopyPixels(new Int32Rect(bitmap.PixelWidth / 2, bitmap.PixelHeight / 2, 1, 1), pixel, 4, 0);
                Check(pixel[0] == 255 && pixel[3] == 255, "Actual artwork must render without missing pixels at each raster DPI.");
                bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                Check(pixel[3] == 0, "Rounded artwork must not paint outside the card corners.");
            }
            Console.WriteLine("Account artwork UI passed: late completion isolation, identity change, shared frozen local images, file replacement, missing-data fallback and DPI layout.");
        }
        finally { host.Close();AccountCardArtwork.LoadArtwork = originalLoader;Directory.Delete(directory, true); }
    }
    private static DrawingImage Image(Color color) { var image = new DrawingImage(new GeometryDrawing(new SolidColorBrush(color), null, new RectangleGeometry(new Rect(0, 0, 800, 450))));image.Freeze();return image; }
    private static void SaveImage(string path, Color color, int width)
    {
        var visual = new DrawingVisual();using (var dc = visual.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, width, 800));
        var bitmap = new RenderTargetBitmap(width, 800, 96, 96, PixelFormats.Pbgra32);bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file = File.Create(path);encoder.Save(file);
    }
    private static void Pump() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
    private static void Until(Func<bool> ready)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!ready()) { Pump();if (clock.Elapsed.TotalSeconds > 10) throw new TimeoutException("Account artwork did not finish in the native UI check.");Thread.Sleep(1); }
    }
}
