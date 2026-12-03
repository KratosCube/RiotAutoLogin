using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RiotAutoLogin;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using TabControl = System.Windows.Controls.TabControl;
using DataGrid = System.Windows.Controls.DataGrid;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Brush = System.Windows.Media.Brush;

internal static partial class PerformanceUiChecks
{
    private static void CheckResponsivePolish(MainWindow window, TabControl tabs)
    {
        double width = window.Width, height = window.Height, minWidth = window.MinWidth, minHeight = window.MinHeight;
        try
        {
            window.MinWidth = 960; window.MinHeight = 640; window.Width = 960; window.Height = 640;
            window.UpdateLayout(); window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Check(tabs.TabStripPlacement == Dock.Top, "A narrow native shell must release the sidebar width for its content.");
            var live = (PerformanceView)((ContentControl)window.FindName("performanceHost")).Content;
            ((TabControl)live.FindName("Workspace")).SelectedItem = live.FindName("ReviewTab");
            ((System.Windows.Controls.Button)live.FindName("BackToHistory")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.UpdateLayout();
            var table = (DataGrid)live.FindName("Matches");
            AccountGridChecks.Capture(window, "polish-native-960-preview.png");
            Check(table.ActualWidth > 800 && table.ActualHeight > 160, $"The narrow shell must retain usable history space with filters and navigation visible: table {table.ActualWidth:F0}×{table.ActualHeight:F0}, window {window.ActualWidth:F0}×{window.ActualHeight:F0}.");
            tabs.SelectedItem = window.FindName("AccountsTab"); window.UpdateLayout();
            var form = (ScrollViewer)window.FindName("accountFormScroll");
            Check(form.ScrollableWidth <= 1, "The account editor must fit horizontally in a compact shell.");
            var save = (FrameworkElement)window.FindName("btnUpdateAccount"); save.BringIntoView(); window.UpdateLayout();
            var rect = save.TransformToAncestor(form).TransformBounds(new Rect(save.RenderSize));
            Check(new Rect(0, 0, form.ActualWidth + 1, form.ActualHeight + 1).Contains(rect), "Account saving must remain reachable by vertical scrolling at compact heights.");
        }
        finally
        {
            window.MinWidth = minWidth; window.MinHeight = minHeight; window.Width = width; window.Height = height;
            tabs.SelectedItem = window.FindName("PerformanceTab"); window.UpdateLayout();
        }

        // Off-screen WPF roots carry real DPI metadata and rasterize at matching
        // pixel densities. This covers layout/text rendering, not monitor moves.
        var view = new PerformanceView(() => Array.Empty<Account>(), default);
        var root = new Border { Background = (Brush)System.Windows.Application.Current.FindResource("MainBackgroundBrush"), Child = view, UseLayoutRounding = true };
        T Field<T>(string name) => (T)view.FindName(name);
        var scope = new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" };
        var sizes = new[] { (620, 420, 1.0), (720, 460, 1.25), (860, 520, 1.5), (1020, 560, 2.0), (1260, 680, 1.25), (1640, 900, 1.0) };
        void Layout(int w, int h)
        {
            root.Measure(new Size(w, h)); root.Arrange(new Rect(0, 0, w, h)); root.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            root.UpdateLayout();
        }
        void Capture(string name, int w, int h, double scale)
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
            Directory.CreateDirectory("build");
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create("build/polish-" + name + ".png"); encoder.Save(file);
        }
        foreach (var (w, h, scale) in sizes)
        {
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            view.ShowFixture(scope, Fixture());
            Field<TabControl>("Workspace").SelectedItem = view.FindName("OverviewTab"); Field<ScrollViewer>("OverviewScroll").ScrollToTop();
            Layout(w, h); Capture($"overview-{w}-{scale * 100:0}", w, h, scale);
            var trend = Field<ContentControl>("TrendHost");
            Check(Math.Abs(VisualTreeHelper.GetDpi(trend).DpiScaleX - scale) < .001, "DPI must propagate into the actual chart visual.");
            Check(Field<AdaptiveGrid>("TrendGrid").Columns == (w >= 900 ? 3 : w >= 600 ? 2 : 1), "Trend graphs must reflow according to their inner available width.");
            Check(trend.ActualWidth >= 240 && Field<ScrollViewer>("OverviewScroll").ScrollableWidth <= 1, "Readable charts must fit without page-wide horizontal scroll at every DPI.");
            var numbers = new[] { "WinsValue", "KdaValue", "CsValue", "DamageValue", "KpValue", "VisionValue" }.Select(Field<TextBlock>).ToArray();
            Check(numbers.All(n => n.ActualWidth >= n.DesiredSize.Width - 1), "KPI numbers must never be clipped to fit extra columns.");
            Field<TabControl>("Workspace").SelectedItem = view.FindName("ReviewTab");
            Field<System.Windows.Controls.Button>("BackToHistory").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Layout(w, h); Capture($"history-{w}-{scale * 100:0}", w, h, scale);
            var matches = Field<DataGrid>("Matches");
            Check(matches.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(c => c.ActualWidth) <= matches.ActualWidth + 1, "Every visible history column must fit inside the viewport.");
            matches.SelectedIndex = 0;
            // Invoke the same row action, without relying on a native keyboard source.
            var row = (DataGridRow)matches.ItemContainerGenerator.ContainerFromIndex(0);
            VisualChildren(row).OfType<System.Windows.Controls.Button>().First(b => b.Content?.ToString() == "Review →").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Field<ScrollViewer>("ReviewScroll").ScrollToTop(); Layout(w, h);
            Check(!Field<Expander>("EventLog").IsExpanded && !Field<Expander>("VisionExplorer").IsExpanded, "Long evidence feeds must be optional on first opening a match.");
            Field<Expander>("VisionExplorer").IsExpanded = true;
            Field<Expander>("VisionExplorer").BringIntoView(); Layout(w, h);
            Capture($"vision-{w}-{scale * 100:0}", w, h, scale);
            Check(Field<ItemsControl>("VisionPlacedRows").Items.Count == 13 && Field<ItemsControl>("VisionObjectives").Items.Count > 0, "Vision detail must show partial-game intervals and the actual objective evidence.");
            var objective = VisualChildren(Field<ItemsControl>("VisionObjectives")).OfType<System.Windows.Controls.Button>().First();
            var evidence = (VisionObjective)objective.Tag;
            objective.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Layout(w, h);
            Check(Field<Expander>("MomentExplorer").IsExpanded && Field<System.Windows.Controls.Slider>("Replay").Value == evidence.Seconds,
                "Selecting vision evidence must open the precise pre-objective context on the shared game clock.");
            Field<Expander>("VisionExplorer").IsExpanded = false; Field<Expander>("MomentExplorer").IsExpanded = false;
            Field<ContentControl>("LevelHost").BringIntoView(); Layout(w, h);
            Capture($"progress-{w}-{scale * 100:0}", w, h, scale);
            Check(Field<ScrollViewer>("ReviewScroll").ScrollableWidth <= 1, "Review sections must reflow without horizontal page overflow.");
            Field<TabControl>("Workspace").SelectedItem = view.FindName("PicksTab"); Layout(w, h);
            Capture($"picks-{w}-{scale * 100:0}", w, h, scale);
            Check(Field<ScrollViewer>("PicksScroll").ScrollableWidth <= 1 && Field<DataGrid>("PickGrid").ActualWidth >= 340, "Pick evidence must remain readable after it stacks below the chart.");
        }
        root.Child = null;
        Console.WriteLine("Polish UI checks passed: native 960×640 shell, 620–1640 DIP layouts, 100/125/150/200% DPI, unclipped KPIs/history, adaptive comparisons and precise vision context.");
    }
}
