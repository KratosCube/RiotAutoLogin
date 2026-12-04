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
    private static void CheckResizeViewport()
    {
        var stack = new System.Windows.Controls.StackPanel();
        var charts = Enumerable.Range(0, 12).Select(i => new PerformanceChart { Height = 250, Values = Enumerable.Range(0, 5000).Select(n => Math.Sin(n * .02) * 100).ToArray() }).ToArray();
        foreach (var chart in charts) stack.Children.Add(chart);
        var scroll = new System.Windows.Controls.ScrollViewer { Content = stack, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled };
        var window = new Window { Width = 900, Height = 500, Content = scroll, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow };
        void Flush() { window.UpdateLayout(); window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); }
        try
        {
            window.Show(); Flush();
            // Warm every scene, as if the user had already scrolled through the review.
            foreach (var chart in charts) Draw(chart.DrawTo);
            int[] before = charts.Select(c => c.SceneBuildCount).ToArray();
            var samples = new double[16]; long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < samples.Length; i++)
            {
                var timer = Stopwatch.StartNew(); window.Width = 800 + i * 7; Flush(); samples[i] = timer.Elapsed.TotalMilliseconds;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Check(charts.Skip(3).Select((c, i) => c.SceneBuildCount == before[i + 3]).All(v => v), "Resizing must not rebuild any warmed off-screen chart scene. " + string.Join("; ", charts.Select((c, i) => $"{i}: {before[i]}->{c.SceneBuildCount}")));
            scroll.ScrollToBottom(); Flush();
            Check(charts[^1].SceneBuildCount > before[^1] && charts[^1].PlotBounds.Width > 600, "Scrolling back to a skipped chart must rebuild it at the exact current viewport width. " + $"builds {before[^1]}->{charts[^1].SceneBuildCount}, plot {charts[^1].PlotBounds}, size {charts[^1].RenderSize}, offset {scroll.VerticalOffset}");
            var exact = Pixels(Draw(charts[^1].DrawTo));
            Check(exact.SequenceEqual(Pixels(Draw(charts[^1].DrawTo, true))), "Revealed chart scenes must remain pixel-equivalent after viewport resize suppression.");
            Array.Sort(samples);
            Directory.CreateDirectory("build");
            File.WriteAllText("build/performance-resize-benchmark.json", JsonSerializer.Serialize(new { Fixture = "native WPF window; 12 warmed charts x 5000 samples; 16 live resize steps", MedianMs = samples[8], P95Ms = samples[15], AllocatedBytesPerStep = allocated / 16, OffscreenRebuilds = 0 }));
            Console.WriteLine($"Resize benchmark (offline native window): median {samples[8]:F2} ms, p95 {samples[15]:F2} ms; {allocated / 16} B/step; zero off-screen scene rebuilds.");
            Check(samples[15] < 500, "Live resize steps must remain within a conservative Windows CI responsiveness budget.");
        }
        finally { window.Close(); }
    }
    internal static void Run()
    {
        CheckResizeViewport();
        var charts = Enumerable.Range(0, 6).Select(metric => new PerformanceChart
        {
            Width = 900, Height = 300, Unit = "Offline metric " + metric, Kind = metric == 5 ? PerformanceChartKind.Results : PerformanceChartKind.Points,
            Values = Enumerable.Range(0, 5000).Select(i => metric == 5 ? (i % 3 == 0 ? 0.0 : 100.0) : i % 177 == 0 ? double.NaN : 100 + Math.Sin(i * .02) * 50 + metric).ToArray(),
            Average = Enumerable.Range(0, 5000).Select(i => 100 + Math.Cos(i * .02) * 20).ToArray(),
            Labels = Enumerable.Range(0, 5000).Select(i => "Recorded game " + i).ToArray(),
            XValues = Enumerable.Range(0, 5000).Select(i => i / 60.0).ToArray()
        }).ToArray();
        foreach (var chart in charts) chart.Average = PerformanceAnalysis.Rolling(chart.Values);
        foreach (var chart in charts) { chart.Measure(new Size(900, 300)); chart.Arrange(new Rect(0, 0, 900, 300)); Draw(chart.DrawTo); }
        void Frame(int i, bool fresh)
        {
            foreach (var chart in charts) { chart.SelectPoint((i * 43 + 77) % 5000, false); Draw(chart.DrawTo, fresh); }
        }
        Frame(1, false); // Warm font and JIT paths before either timing series.
        var cold = Measure(Frame, true, 12);
        Check(cold.AllocatedBytesPerFrame < 8_000_000, "Dense chart construction must batch vector primitives rather than allocate thousands of WPF drawing objects.");
        int builds = charts.Sum(c => c.SceneBuildCount);
        var retained = Measure(Frame, false, 40);
        Check(charts.Sum(c => c.SceneBuildCount) == builds, "Linked chart cursor sweeps must not reconstruct axes or series for 5,000 raw samples.");
        Check(retained.AllocatedBytesPerFrame < cold.AllocatedBytesPerFrame * .5, "Retained linked-chart draws must allocate less than half of cold reconstruction.");
        Check(retained.P95Ms < 100, "Cached six-chart cursor draws must stay within the generous CI responsiveness guard.");
        foreach (var chart in charts) Check(Pixels(Draw(chart.DrawTo)).SequenceEqual(Pixels(Draw(chart.DrawTo, true))), "Every overview chart kind must be pixel-identical between retained and cold draws.");
        Check(charts.Take(5).All(c => c.RangeColumnCount > 0 && c.RangeColumnCount <= c.PlotBounds.Width) && charts[5].ResultBucketCount < 5000,
            "Dense scatter columns and W/L cells must stay bounded by plot width while retaining all raw games.");
        Check(charts[5].ResultStripBounds.Top > charts[5].PlotBounds.Bottom && charts[5].ResultStripBounds.Bottom < charts[5].ReadoutBounds.Top,
            "The categorical result strip must sit outside the percentage plot and leave the exact footer clear.");
        charts[5].SelectPoint(1, false); Draw(charts[5].DrawTo);
        Check(charts[5].ReadoutText.Contains("1/2 wins") && charts[5].ReadoutText.Contains("50%"), "The initial rolling win rate must disclose its actual partial-window denominator.");
        var singleResult = new PerformanceChart { Width = 900, Height = 300, Kind = PerformanceChartKind.Results, Values = new[] { 100.0 }, Average = new[] { 100.0 }, FixedMinimum = 0, FixedMaximum = 100 };
        singleResult.Measure(new Size(900, 300)); singleResult.Arrange(new Rect(0, 0, 900, 300)); singleResult.SelectPoint(0, false); Draw(singleResult.DrawTo);
        Check(singleResult.ResultBucketCount == 1 && singleResult.ReadoutText.Contains("1/1 wins") && singleResult.ReadoutText.Contains("100%"), "A one-game result must remain visible and disclose its one-game denominator.");
        var first = charts[0]; first.SelectPoint(177, false);
        Check(Pixels(Draw(first.DrawTo)).SequenceEqual(Pixels(Draw(first.DrawTo, true))), "Retained and freshly rebuilt scenes must render identical pixels, including gaps and cursor overlays.");
        Check(first.ReadoutText.Contains("—"), "Exact readouts must preserve missing raw observations.");
        var objectives = new PerformanceChart { Width = 900, Height = 300, Values = new[] { 0.0, 1000.0 }, XValues = new[] { 0.0, 30.0 },
            Markers = Enumerable.Range(0, 500).Select(i => new ChartMarker(i * 30.0 / 500, "Event " + i, i % 2 == 0 ? "ELITE_MONSTER_KILL" : "BUILDING_KILL", i % 2 == 0 ? 100 : 200)).ToArray() };
        objectives.Measure(new Size(900, 300)); objectives.Arrange(new Rect(0, 0, 900, 300)); Draw(objectives.DrawTo);
        Check(objectives.ObjectiveEventCount == 500 && objectives.ObjectiveBounds.Length < 100 && objectives.ObjectiveBounds.All(b => b.Bottom < objectives.PlotBounds.Top),
            "Objective symbols must sit outside the plot and retain every event through bounded grouping.");
        var hit = objectives.ObjectiveBounds[0]; var at = new System.Windows.Point(hit.Left + hit.Width / 2, hit.Top + hit.Height / 2);
        int objectiveBuilds = objectives.SceneBuildCount;
        Check(objectives.InspectObjectiveAt(at), "Objective markers must expose real hit targets."); Draw(objectives.DrawTo);
        Check(objectives.ReadoutText.Contains("Event 0") && objectives.ReadoutBounds.Top > objectives.PlotBounds.Bottom && objectives.SceneBuildCount == objectiveBuilds,
            "Objective hover must disclose exact event context below the graph without rebuilding its scene.");
        Check(Pixels(Draw(objectives.DrawTo)).SequenceEqual(Pixels(Draw(objectives.DrawTo, true))), "Objective hover must be identical in retained and fresh draws.");
        ChartMarker? chosen = null; objectives.ObjectiveSelected += marker => chosen = marker;
        Check(objectives.ChooseAt(at) && chosen != null && objectives.Markers.Contains(chosen), "Selecting a grouped marker must use an exact saved event time, not a resource snapshot.");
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
        var advantage = new PerformanceChart { Width = 900, Height = 300, Kind = PerformanceChartKind.Lead, CenteredZero = true, IntegerAxis = true,
            Values = new[] { -100.0, 100.0, double.NaN, -50.0, -25.0, 0.0, 50.0 } };
        advantage.Measure(new Size(900, 300)); advantage.Arrange(new Rect(0, 0, 900, 300)); Draw(advantage.DrawTo);
        Check(advantage.PositiveAreaSegments == 2 && advantage.NegativeAreaSegments == 3 && advantage.Scale!.Minimum == -advantage.Scale.Maximum,
            "Diverging lead areas must split zero crossings, leave missing intervals unfilled and use symmetric signed axes.");
        Check(Pixels(Draw(advantage.DrawTo)).SequenceEqual(Pixels(Draw(advantage.DrawTo, true))), "Signed areas must also retain pixel-equivalent scenes.");
        advantage.SelectPoint(0, false); Draw(advantage.DrawTo); Check(advantage.ReadoutText.Contains("-100"), "A negative advantage must remain a signed exact observation.");
        int advantageBuilds = advantage.SceneBuildCount; advantage.Kind = PerformanceChartKind.Line; Draw(advantage.DrawTo);
        Check(advantage.SceneBuildCount == advantageBuilds + 1, "Changing chart kind must invalidate cached artwork.");
        var atlas = new EventTimeline { Width = 900, Duration = 1800, PlayerId = 1,
            Events = Enumerable.Range(0, 5000).Select(i => new ReviewEvent { Seconds = i * 1800 / 5000, Kind = i % 11 == 0 ? "CHAMPION_KILL" : "WARD_PLACED", Actor = i % 10 + 1, Team = i % 2 == 0 ? 100 : 200 }).ToArray() };
        atlas.Measure(new Size(900, 266)); atlas.Arrange(new Rect(0, 0, 900, 266)); Draw(atlas.DrawTo);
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
