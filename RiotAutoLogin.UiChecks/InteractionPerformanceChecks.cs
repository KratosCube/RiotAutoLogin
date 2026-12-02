using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Size = System.Windows.Size;

internal static class InteractionPerformanceChecks
{
    private sealed record Timing(double MedianMs, double P95Ms, long AllocatedBytesPerFrame);
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static DrawingVisual Draw(Action<DrawingContext, bool> draw, bool fresh = false)
    {
        var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) draw(dc, fresh); return visual;
    }
    private static Timing Measure(Action<int, bool> draw, bool fresh, int runs)
    {
        var samples = new double[runs];
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < runs; i++) { var timer = Stopwatch.StartNew(); draw(i, fresh); samples[i] = timer.Elapsed.TotalMilliseconds; }
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Array.Sort(samples);
        return new(samples[runs / 2], samples[Math.Min(runs - 1, (int)Math.Ceiling(runs * .95) - 1)], bytes / runs);
    }
    private static byte[] Pixels(DrawingVisual visual)
    {
        var bitmap = new RenderTargetBitmap(900, 300, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var bytes = new byte[900 * 300 * 4]; bitmap.CopyPixels(bytes, 900 * 4, 0); return bytes;
    }
    internal static void Run()
    {
        var charts = Enumerable.Range(0, 6).Select(metric => new PerformanceChart
        {
            Width = 900, Height = 300, Unit = "Offline metric " + metric,
            Values = Enumerable.Range(0, 5000).Select(i => i % 177 == 0 ? double.NaN : 100 + Math.Sin(i * .02) * 50 + metric).ToArray(),
            Average = Enumerable.Range(0, 5000).Select(i => 100 + Math.Cos(i * .02) * 20).ToArray(),
            Labels = Enumerable.Range(0, 5000).Select(i => "Recorded game " + i).ToArray(),
            XValues = Enumerable.Range(0, 5000).Select(i => i / 60.0).ToArray()
        }).ToArray();
        foreach (var chart in charts) { chart.Measure(new Size(900, 300)); chart.Arrange(new Rect(0, 0, 900, 300)); Draw(chart.DrawTo); }
        void Frame(int i, bool fresh)
        {
            foreach (var chart in charts) { chart.SelectPoint((i * 43 + 77) % 5000, false); Draw(chart.DrawTo, fresh); }
        }
        Frame(1, false); // Warm font and JIT paths before either timing series.
        var cold = Measure(Frame, true, 12);
        int builds = charts.Sum(c => c.SceneBuildCount);
        var retained = Measure(Frame, false, 40);
        Check(charts.Sum(c => c.SceneBuildCount) == builds, "Linked chart cursor sweeps must not reconstruct axes or series for 5,000 raw samples.");
        Check(retained.AllocatedBytesPerFrame < cold.AllocatedBytesPerFrame * .5, "Retained linked-chart draws must allocate less than half of cold reconstruction.");
        Check(retained.P95Ms < 100, "Cached six-chart cursor draws must stay within the generous CI responsiveness guard.");
        var first = charts[0]; first.SelectPoint(177, false);
        Check(Pixels(Draw(first.DrawTo)).SequenceEqual(Pixels(Draw(first.DrawTo, true))), "Retained and freshly rebuilt scenes must render identical pixels, including gaps and cursor overlays.");
        Check(first.ReadoutText.Contains("—"), "Exact readouts must preserve missing raw observations.");
        int before = first.SceneBuildCount;
        first.HighlightStart = 5; first.HighlightEnd = 8; Draw(first.DrawTo);
        first.Stepped = true; Draw(first.DrawTo);
        first.Values = first.Values.Select(v => v + 1).ToArray(); Draw(first.DrawTo);
        first.Width = 800; first.Measure(new Size(800, 300)); first.Arrange(new Rect(0, 0, 800, 300)); Draw(first.DrawTo);
        Check(first.SceneBuildCount == before + 4 && first.HighlightBounds != null, "Interval, stepped mode, replacement data and resize must invalidate their cached scene.");
        first.XValues = new[] { 0.0, 10.0166666667, 15.0 }; first.Values = new[] { 1.0, double.NaN, 3.0 };
        first.SelectAtOrBefore(10); Check(first.SelectedIndex == 0, "Time selection must not invent an observation before its recorded timestamp.");
        first.SelectAtOrBefore(10.0166666667); Check(first.SelectedIndex == 1, "Binary lookup must select the exact irregular sample, even if its value is unknown.");
        first.SelectAtOrBefore(-1); Check(first.SelectedIndex == -1, "Time before the first sample must remain unselected.");
        var atlas = new EventTimeline { Width = 900, Duration = 1800, PlayerId = 1,
            Events = Enumerable.Range(0, 5000).Select(i => new ReviewEvent { Seconds = i * 1800 / 5000, Kind = i % 11 == 0 ? "CHAMPION_KILL" : "WARD_PLACED", Actor = i % 10 + 1, Team = i % 2 == 0 ? 100 : 200 }).ToArray() };
        atlas.Measure(new Size(900, 248)); atlas.Arrange(new Rect(0, 0, 900, 248)); Draw(atlas.DrawTo);
        void AtlasFrame(int i, bool fresh) { atlas.CursorSeconds = i * 23; Draw(atlas.DrawTo, fresh); }
        var atlasCold = Measure(AtlasFrame, true, 12); before = atlas.SceneBuildCount;
        var atlasRetained = Measure(AtlasFrame, false, 40);
        Check(atlas.SceneBuildCount == before && atlas.Events.Length == 5000 && atlas.ClusterCount < 1000, "Cursor movement must reuse the dense atlas's clusters without dropping source events.");
        Check(atlasRetained.AllocatedBytesPerFrame < atlasCold.AllocatedBytesPerFrame * .5, "Atlas cursor draws must avoid allocating event groups repeatedly.");
        atlas.Events = atlas.Events.Take(5).ToArray(); Draw(atlas.DrawTo);
        Check(atlas.SceneBuildCount == before + 1, "Changing event filters must rebuild hit targets as well as artwork.");
        Directory.CreateDirectory("build");
        File.WriteAllText("build/performance-interaction-benchmark.json", JsonSerializer.Serialize(new
        { Fixture = "offline; six charts × 5000 raw samples; atlas × 5000 events", ColdCharts = cold, RetainedCharts = retained, ColdAtlas = atlasCold, RetainedAtlas = atlasRetained }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Interaction benchmark (offline): six-chart cold/cached median {cold.MedianMs:F2}/{retained.MedianMs:F2} ms, cached p95 {retained.P95Ms:F2} ms; allocation {cold.AllocatedBytesPerFrame}/{retained.AllocatedBytesPerFrame} B per frame. Atlas cold/cached {atlasCold.MedianMs:F2}/{atlasRetained.MedianMs:F2} ms.");
    }
}
