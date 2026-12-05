using RiotAutoLogin;
using System.IO;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using System.Windows;
using System.Windows.Controls;
using TabControl = System.Windows.Controls.TabControl;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using ListBox = System.Windows.Controls.ListBox;
using Point = System.Windows.Point;

internal static partial class PerformanceUiChecks
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static void Run(MainWindow window, TabControl tabs)
    {
        var previousLoader = ChampionPortrait.LoadImage;
        var previousAssets = PerformanceAssetIcon.LoadImage;
        PerformanceAssetIcon.LoadImage = (patch, kind, id) => Task.FromResult(FixtureAsset(kind, id));
        ChampionPortrait.LoadImage = name => Task.FromResult(FixturePortrait(name));
        try { CheckEventSymbols(); RunCore(window, tabs); CheckResponsivePolish(window, tabs); CheckMultipleAccounts(window); MeasureLargeHistory(window, (PerformanceView)((ContentControl)window.FindName("performanceHost")).Content); InteractionPerformanceChecks.Run(); CheckPortraitRecycling(); }
        finally { ChampionPortrait.LoadImage = previousLoader; PerformanceAssetIcon.LoadImage = previousAssets; }
    }
    private static void CheckEventSymbols()
    {
        var codes = new[] { "DRAGON", "BARON_NASHOR", "RIFTHERALD", "HORDE", "ATAKHAN", "BUILDING_KILL TOP_LANE TOWER_BUILDING", "BUILDING_KILL INHIBITOR_BUILDING", "WARD_KILL", "SKILL_LEVEL_UP", "CHAMPION_KILL" };
        var icons = codes.Select(code => new MatchEventIcon { Code = code }).ToArray();
        Check(icons.Select(i => i.IconKind).Distinct().Count() == codes.Length && icons.All(i => i.Source.IsFrozen), "Objective and event illustrations must have distinct cached frozen artwork.");
        Check(ReferenceEquals(icons[0].Source, new MatchEventIcon { Code = "ELITE_MONSTER_KILL DRAGON INFERNAL" }.Source), "Objective illustrations must reuse one drawing across virtualized event rows.");
        Check(new MatchEventIcon { Code = "NEW_UNKNOWN_EVENT" }.IconKind == "Event", "Unknown saved events must retain a neutral fallback rather than pretending to be an objective.");
    }
    private static void CheckMultipleAccounts(MainWindow window)
    {
        var host = (ContentControl)window.FindName("performanceHost"); var previous = host.Content;
        string directory = Path.Combine(Path.GetTempPath(), "RiotAutoLogin-multiple-accounts-" + Guid.NewGuid().ToString("N"));
        var store = new RiotAutoLogin.Services.PerformanceStore(directory);
        var firstAccount = new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" };
        var secondAccount = new Account { GameName = "Alt", TagLine = "TEST", Region = "euw1" };
        var first = Fixture(); var second = Fixture(); second.Puuid = "alternate"; second.Timelines.Clear();
        foreach (var pair in first.Games)
        {
            var other = second.Games[pair.Key]; other.OwnId = 6;
            foreach (var player in pair.Value.Players.Concat(other.Players))
            {
                player.Win = player.Team == 100 ? pair.Value.Own.Win : !pair.Value.Own.Win;
                if (player.Id == 6) player.Puuid = "alternate";
            }
        }
        string firstId = RiotAutoLogin.Services.AnnualCsStore.Identity(firstAccount), secondId = RiotAutoLogin.Services.AnnualCsStore.Identity(secondAccount);
        store.Save(firstId, first); store.Save(secondId, second); store.SaveSelection(new[] { firstId, secondId });
        var snapshots = Directory.GetFiles(directory).Where(p => Path.GetFileName(p) != "selected-accounts.json").ToDictionary(p => p, File.ReadAllBytes);
        var view = new PerformanceView(() => new[] { firstAccount, secondAccount }, default, store); host.Content = view;
        T Field<T>(string name) => (T)view.FindName(name);
        void Pump(Func<bool> done)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!done())
            {
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                if (timer.Elapsed.TotalSeconds > 10) throw new Exception("Multiple-account selection did not finish: " + Field<TextBlock>("Status").Text);
                System.Threading.Thread.Sleep(1);
            }
            window.UpdateLayout();
        }
        void Apply() { var task = view.ApplyAccountSelectionAsync(); Pump(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
        void OpenPicker()
        {
            Field<System.Windows.Controls.Button>("Accounts").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); Field<ListBox>("AccountOptions").UpdateLayout();
        }
        try
        {
            Pump(() => Field<TextBlock>("Status").Text.Contains("2/2 accounts loaded"));
            Check(Field<DataGrid>("Matches").Items.Count == 40 && Field<TextBlock>("Summary").Text.Contains("20 unique matches") && Field<TextBlock>("WinsValue").Text.Contains("50.0"), "Combined overview must show two player perspectives per shared match, weighted together with an explicit unique-match count.");
            Field<TabControl>("Workspace").SelectedItem = view.FindName("PicksTab"); window.UpdateLayout();
            Check(Field<DataGrid>("PickGrid").Items.Cast<PickRecommendation>().Sum(p => p.Games) == 40, "Combined picks must retain both selected account observations.");
            Field<TabControl>("Workspace").SelectedItem = view.FindName("OverviewTab"); window.UpdateLayout();
            AccountGridChecks.Capture(window, "performance-multiple-overview-preview.png");
            OpenPicker();
            var boxes = VisualChildren(Field<ListBox>("AccountOptions")).OfType<System.Windows.Controls.CheckBox>().ToArray();
            Check(boxes.Length == 2 && boxes.All(b => b.IsChecked == true), "Account popup must expose checked boxes for the remembered selection.");
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                var child = (FrameworkElement)Field<System.Windows.Controls.Primitives.Popup>("AccountPopup").Child;
                var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(child.ActualWidth), (int)Math.Ceiling(child.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32); image.Render(child);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                using var output = File.Create("build/performance-account-picker-preview.png"); encoder.Save(output);
            }
            boxes[0].IsChecked = false;
            Check(Field<DataGrid>("Matches").Items.Count == 40, "Draft checkbox changes must not reload the analysis before Apply.");
            Apply(); Check(Field<DataGrid>("Matches").Items.Count == 20 && Field<DataGrid>("Matches").Items.Cast<PerformanceMatch>().All(g => g.OwnId == 6 && g.SourceLabel.Contains("Alt#TEST")), "Unchecking the primary account must leave only the selected account's player perspective.");
            Field<TabControl>("Workspace").SelectedItem = view.FindName("ReviewTab"); window.UpdateLayout();
            var matches = Field<DataGrid>("Matches"); matches.SelectedIndex = 0;
            matches.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Check(Field<TextBlock>("DetailTitle").Text.Contains("Syndra") && Field<TextBlock>("PlayerContext").Text.Contains("Alt#TEST") && !Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled, "Opening a shared match must keep the owning account and reuse its full saved timeline without a new download.");
            Field<System.Windows.Controls.Button>("BackToHistory").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Field<System.Windows.Controls.Button>("SelectAllAccounts").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Apply();
            Check(matches.Items.Count == 40 && store.LoadSelection()!.Length == 2, "Select all must restore both accounts and remember the choice.");
            AccountGridChecks.Capture(window, "performance-multiple-history-preview.png");
            Field<System.Windows.Controls.Button>("ClearAccounts").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Apply();
            Check(matches.Items.Count == 0 && !Field<System.Windows.Controls.Button>("Sync").IsEnabled && store.LoadSelection()!.Length == 0, "An explicitly empty selection must stay empty and disable imports.");
            string firstPath = snapshots.Single(p => System.Text.Json.JsonSerializer.Deserialize<PerformanceHistory>(p.Value)!.Puuid == first.Puuid).Key;
            File.WriteAllText(firstPath, "broken-history");
            Field<System.Windows.Controls.Button>("SelectAllAccounts").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Apply();
            Check(matches.Items.Count == 20 && Field<TextBlock>("Status").Text.Contains("1/2 accounts loaded") && File.ReadAllText(firstPath) == "broken-history", "A damaged account cache must be reported and excluded while healthy selected histories remain available, without overwriting the damaged file.");
            File.WriteAllBytes(firstPath, snapshots[firstPath]); Apply();
            Check(matches.Items.Count == 40 && snapshots.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)), "Changing account selections must never write or merge the individual match-history files.");
            Console.WriteLine("Multiple-account WPF checks passed: real cached histories, remembered checkboxes, staged Apply, combined overview/picks, owning-player review, shared timeline reuse, empty selection, partial read errors and unchanged source files.");
        }
        finally { Field<System.Windows.Controls.Primitives.Popup>("AccountPopup").IsOpen = false; host.Content = previous; Directory.Delete(directory, true); }
    }
    private static void MeasureLargeHistory(MainWindow window, PerformanceView view)
    {
        T Field<T>(string name) => (T)view.FindName(name);
        var history = new PerformanceHistory { Puuid = "fixture" };
        var examples = Fixture().Games.Values.Take(2).ToArray();
        for (int i = 0; i < 5000; i++)
        {
            var example = examples[i % 2];
            var game = new PerformanceMatch { Id = "OFFLINE_" + i, DetailVersion = 2, OwnId = 1, Seconds = 1800, Started = DateTimeOffset.UtcNow.AddMinutes(-i - 1).ToUnixTimeSeconds(), Queue = 420, Patch = "16.23", Players = example.Players.Select(p => new PerformancePlayer
            { Id = p.Id, Team = p.Team, Puuid = p.Puuid, Name = p.Name, Champion = p.Champion, Role = p.Role, Win = p.Win,
              Kills = p.Kills, Deaths = p.Deaths, Assists = p.Assists, Cs = p.Cs, Damage = p.Damage, Gold = p.Gold, Vision = p.Vision,
              Items = new(p.Items), Runes = new(p.Runes) }).ToList() };
            history.Games[game.Id] = game;
        }
        Field<ComboBox>("Queue").SelectedIndex = 0; Field<ComboBox>("Role").SelectedIndex = 0;
        Field<ComboBox>("Champion").SelectedIndex = 0; Field<ComboBox>("MatchOutcome").SelectedIndex = 0;
        Field<TabControl>("Workspace").SelectedItem = view.FindName("ReviewTab");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        view.ShowFixture(new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" }, history);
        window.UpdateLayout(); window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        double openMs = timer.Elapsed.TotalMilliseconds;
        var matches = Field<DataGrid>("Matches");
        Check(matches.Items.Count == 5000 && VisualChildren(matches).OfType<DataGridRow>().Count() < 60, "A 5,000-game library must keep row virtualization rather than realize the whole history.");
        int builds = view.LibraryBuildCount;
        var search = Field<System.Windows.Controls.TextBox>("MatchSearch");
        foreach (string text in new[] { "A", "Ah", "Ahr", "Ahri" }) search.Text = text;
        Check(view.LibraryBuildCount == builds, "Typing a search must not synchronously rebuild history on every keystroke.");
        timer.Restart(); view.FlushLibrarySearch(); window.UpdateLayout();
        double searchMs = timer.Elapsed.TotalMilliseconds;
        Check(view.LibraryBuildCount == builds + 1 && matches.Items.Count == 2500, "The final debounced query must apply once and retain the correct full sample.");
        view.FlushLibrarySearch();
        Check(view.LibraryBuildCount == builds + 1, "Enter or a flush without a pending query must not rebuild unchanged history.");
        Check(openMs < 3000 && searchMs < 1500, "Large-history navigation must remain inside conservative CI responsiveness guards.");
        Directory.CreateDirectory("build");
        File.WriteAllText("build/performance-history-benchmark.json", System.Text.Json.JsonSerializer.Serialize(new { Games = 5000, OpenMs = openMs, SearchMs = searchMs, RealizedRows = VisualChildren(matches).OfType<DataGridRow>().Count(), ManagedBytes = GC.GetTotalMemory(false), WorkingSetBytes = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 }));
        Console.WriteLine($"History benchmark (offline): 5000 games; open {openMs:F1} ms; search {searchMs:F1} ms; realized rows {VisualChildren(matches).OfType<DataGridRow>().Count()}.");
        search.Text = ""; view.FlushLibrarySearch();
        view.ShowFixture(new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" }, Fixture());
    }
    private static System.Windows.Media.ImageSource? FixtureAsset(string kind, int id)
    {
        string file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Artwork", kind + "-" + id + ".png");
        if (!File.Exists(file)) return null;
        var image = new System.Windows.Media.Imaging.BitmapImage(); image.BeginInit(); image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(file); image.EndInit(); image.Freeze(); return image;
    }
    private static System.Windows.Media.ImageSource? FixturePortrait(string name)
    {
        if (!new[] { "Ahri", "Orianna", "Camille", "Darius", "Zed", "Syndra", "Gnar", "Lillia", "Jinx", "Lulu", "Renekton", "LeeSin", "Caitlyn", "Nautilus" }.Contains(name)) return null;
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit(); image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Portraits", name + ".png"));
        image.EndInit(); image.Freeze(); return image;
    }
    private static void CheckPortraitRecycling()
    {
        var first = new TaskCompletionSource<System.Windows.Media.ImageSource?>();
        var second = new TaskCompletionSource<System.Windows.Media.ImageSource?>();
        var source = FixturePortrait("Ahri");
        ChampionPortrait.LoadImage = name => name == "Orianna" ? first.Task : name == "Ahri" ? second.Task : Task.FromResult<System.Windows.Media.ImageSource?>(null);
        var portrait = new ChampionPortrait { Champion = "Orianna", Width = 36, Height = 36 };
        var panel = new Grid(); panel.Children.Add(portrait);
        var preview = new Window { Width = 160, Height = 120, Content = panel, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow };
        try
        {
            preview.Show(); preview.UpdateLayout();
            void PumpUntil(Func<bool> ready)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
                var timeout = System.Diagnostics.Stopwatch.StartNew();
                timer.Tick += (_, _) => { if (ready() || timeout.Elapsed.TotalSeconds > 2) frame.Continue = false; };
                timer.Start(); try { System.Windows.Threading.Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
                Check(ready(), "The asynchronous portrait completion must return to the owning dispatcher.");
            }
            // Deliberately omit a synchronization context as direct callers and background fixtures can do.
            var context = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(null);
            try { portrait.Champion = "Ahri"; } finally { System.Threading.SynchronizationContext.SetSynchronizationContext(context); }
            second.SetResult(source);
            PumpUntil(() => ReferenceEquals(portrait.PortraitSource, source));
            Check(ReferenceEquals(portrait.PortraitSource, source), "A newly selected champion must receive its own completed portrait.");
            int completed = portrait.CompletedImageRequests;
            first.SetResult(FixturePortrait("Orianna"));
            PumpUntil(() => portrait.CompletedImageRequests > completed);
            Check(ReferenceEquals(portrait.PortraitSource, source), "A delayed old request must not overwrite a recycled row or changed player.");
            portrait.Champion = "Unknown champion"; preview.UpdateLayout();
            Check(!portrait.HasImage && portrait.ActualWidth == 36 && portrait.ActualHeight == 36 && System.Windows.Automation.AutomationProperties.GetName(portrait).Contains("Unknown champion"),
                "Unavailable artwork must retain a named, stable-sized fallback without breaking row alignment.");
        }
        finally { preview.Close(); }
    }
    private static void RunCore(MainWindow window, TabControl tabs)
    {
        var host = (ContentControl)window.FindName("performanceHost");
        Check(host.Content == null, "Analytics must stay lazy during startup.");
        tabs.SelectedItem = window.FindName("PerformanceTab"); window.UpdateLayout();
        if (host.Content is not PerformanceView view) throw new Exception("Analytics navigation did not create its page.");
        T Field<T>(string name) => (T)view.FindName(name);
        PerformanceChart Chart(string name) => (PerformanceChart)Field<ContentControl>(name).Content;
        view.ShowFixture(new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" }, Fixture()); window.UpdateLayout();
        var workspace = Field<TabControl>("Workspace"); var matches = Field<DataGrid>("Matches");
        var summary = Field<TextBlock>("Summary"); var champions = Field<DataGrid>("ChampionGrid");
        Check(summary.Text.Contains("20 games") && matches.Items.Count == 20 && champions.Items.Count == 2, "Saved history must populate all flat workspaces.");
        workspace.SelectedItem = view.FindName("ReviewTab"); window.UpdateLayout();
        Check(Field<FrameworkElement>("HistoryPanel").IsVisible && !Field<FrameworkElement>("ReviewPanel").IsVisible, "Matches must first show the browsable history rather than silently choose a game.");
        Check(VisualChildren(matches).OfType<DataGridRow>().Count(row => row.ActualHeight >= 50) >= 4, "Several match rows must be visible together with result, mode, time, champion and KDA.");
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(VisualChildren(matches).OfType<ChampionPortrait>().Count(p => p.HasImage) >= 4, "Visible history rows must display local champion portraits without network requests.");
        AccountGridChecks.Capture(window, "performance-history-preview.png");
        workspace.SelectedItem = view.FindName("OverviewTab"); window.UpdateLayout();
        Check(Field<TextBlock>("Comparison").Visibility == Visibility.Visible, "Period comparison must be visible without opening another control.");
        string[] trends = { "TrendHost", "DamageTrendHost", "VisionTrendHost", "KpTrendHost", "KdaTrendHost", "WinTrendHost" };
        var trendCharts = trends.Select(Chart).ToArray();
        AccountGridChecks.Capture(window, "performance-overview-preview.png");
        Check(trendCharts.All(c => c.IsVisible && c.Values.Length == 20 && c.PlotBounds.Width > 100), "All six overview graphs must exist together with readable plot areas.");
        Check(Chart("WinTrendHost").Scale?.Minimum == 0 && Chart("WinTrendHost").Scale?.Maximum == 100, "Win-rate axes must stay at 0–100 percent.");
        Check(trendCharts.Take(5).All(c => c.Kind == PerformanceChartKind.Points) && Chart("WinTrendHost").Kind == PerformanceChartKind.Results && Chart("WinTrendHost").ResultBucketCount == 20,
            "Per-game metrics must use points while binary outcomes use categorical W/L cells and a rolling percentage.");
        Check(Chart("KpTrendHost").Scale?.Maximum == 100, "KP must retain a percent scale.");
        var overview = Field<ScrollViewer>("OverviewScroll");
        var bounds = trendCharts.Select(c => c.TransformToAncestor(overview).TransformBounds(new Rect(c.RenderSize))).ToArray();
        Check(bounds[0].Left < bounds[1].Left && bounds[1].Left < bounds[2].Left && Math.Abs(bounds[0].Top - bounds[2].Top) < 1,
            "The first three metrics must be side by side, not hidden behind a metric selector.");
        Check(bounds.Take(3).All(b => b.Bottom <= overview.ActualHeight + 1), "The first chart row must retain bottom axes at minimum window size.");
        Check(bounds[3].Top > bounds[0].Bottom && Math.Abs(bounds[3].Top - bounds[5].Top) < 1, "The remaining metrics must form a second aligned row.");
        trendCharts[1].InspectPoint(7); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-hover-preview.png");
        Check(trendCharts.Take(3).All(c => c.ReadoutBounds.Top > c.PlotBounds.Bottom && c.ReadoutText.Length > 0), "Visible chart footers must remain outside plotted data.");
        trendCharts[1].RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
        Check(trendCharts.All(c => c.SelectedIndex == 7), "Mouse leave must preserve the shared observation for comparison across scrolling.");
        // Off-screen scenes intentionally defer drawing. Reveal the second row to
        // verify its exact synchronized footer, including viewport re-entry.
        trendCharts[3].BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-hover-secondary-preview.png");
        Check(trendCharts.Skip(3).All(c => c.ReadoutBounds.Top > c.PlotBounds.Bottom && c.ReadoutText.Length > 0), "Deferred chart footers must appear outside plotted data on viewport re-entry. " + string.Join("; ", trendCharts.Select((c, i) => $"{i}: selected {c.SelectedIndex}, footer {c.ReadoutText.Length}, bounds {c.ReadoutBounds.Top}/{c.PlotBounds.Bottom}")));
        Check(trendCharts.All(c => c.SelectedIndex == 7), "Hovering a metric must inspect the same game across all six charts.");
        var results = Chart("WinTrendHost"); results.BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-form-results-preview.png");
        Check(results.ChooseAt(new Point(results.ResultStripBounds.Left + .2, results.ResultStripBounds.Top + 5)) && ((PerformanceMatch)matches.SelectedItem).Id == "EUW1_20",
            "Clicking the W/L strip must open that exact raw game, even though its cells are outside the percentage plot.");
        workspace.SelectedItem = view.FindName("OverviewTab"); window.UpdateLayout();
        void ChartKey(System.Windows.Input.Key key) => trendCharts[0].RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        ChartKey(System.Windows.Input.Key.Home); ChartKey(System.Windows.Input.Key.Right);
        Check(trendCharts.All(c => c.SelectedIndex == 1), "Keyboard comparison must keep every chart on the same chronological game.");
        ChartKey(System.Windows.Input.Key.Enter); window.UpdateLayout();
        Check(workspace.SelectedItem == view.FindName("ReviewTab") && ((PerformanceMatch)matches.SelectedItem).Id == "EUW1_19", "Enter must open the keyboard-selected game.");
        workspace.SelectedItem = view.FindName("OverviewTab"); trendCharts[0].SelectPoint(2, true); window.UpdateLayout();
        Check(((PerformanceMatch)matches.SelectedItem).Id == "EUW1_18", "Clicking a chart must open the exact selected game.");
        Field<System.Windows.Controls.Button>("BackToHistory").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
        Check(Field<FrameworkElement>("HistoryPanel").IsVisible, "Back must restore the visible history without losing its selected game.");
        matches.SelectedIndex = 0; matches.ScrollIntoView(matches.SelectedItem); window.UpdateLayout();
        var selectedRow = (DataGridRow)matches.ItemContainerGenerator.ContainerFromItem(matches.SelectedItem);
        VisualChildren(selectedRow).OfType<System.Windows.Controls.Button>().First(b => b.Content?.ToString() == "Review →").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
        Check(Field<FrameworkElement>("ReviewPanel").IsVisible && Field<TextBlock>("DetailTitle").Text.Contains("Orianna"), "The explicit Review action must open the selected row.");
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Check(Field<ChampionPortrait>("DetailPortrait").Champion == "Orianna" && Field<ChampionPortrait>("DetailPortrait").HasImage,
            "The selected player's header must show the matching portrait while keeping the champion text.");
        AccountGridChecks.Capture(window, "performance-review-preview.png");
        Check(VisualChildren(view).OfType<TabControl>().Count() == 1, "Match review must have no nested tab navigation.");
        Check(Field<DataGrid>("BlueTeam").Items.Count == 5 && Field<DataGrid>("RedTeam").Items.Count == 5 && Field<TextBlock>("DetailStats").Text.Contains("65:00"), "Both teams and the selected match must remain available on the same page.");
        Check(Field<ItemsControl>("BuildItems").Items.Count == 2 && Field<ItemsControl>("BuildRunes").Items.Count == 6 && Field<DataGrid>("ReviewStats").Items.Count >= 15, "Loadout and detailed metrics must be present without opening a subtab.");
        Check(!Field<Expander>("MomentExplorer").IsExpanded, "The detailed event explorer must be optional on first opening a match.");
        Check(!Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled, "Opening enriched saved data must not request the timeline again.");
        Field<ContentControl>("TeamGoldHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-economy-preview.png");
        var gold = Chart("TeamGoldHost"); var lead = Chart("TeamLeadHost");
        Check(gold.ObjectiveEventCount == 1 && gold.ObjectiveBounds.Single().Bottom < gold.PlotBounds.Top, "Saved objective events must have separate visible markers above the economy plot.");
        var objectiveBounds = gold.ObjectiveBounds.Single();
        Check(gold.ChooseAt(new Point(objectiveBounds.Left + objectiveBounds.Width / 2, objectiveBounds.Top + 5)) &&
            Field<Expander>("MomentExplorer").IsExpanded && Field<System.Windows.Controls.Slider>("Replay").Value == 900,
            "Selecting an economy event must open its exact saved objective context on the shared game clock.");
        Field<Expander>("MomentExplorer").IsExpanded = false;
        Field<ContentControl>("TeamGoldHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-objective-markers-preview.png");
        Check(lead.Kind == PerformanceChartKind.Lead && lead.PositiveName == "Blue ahead" && lead.NegativeName == "Red ahead" && lead.Scale!.Minimum == -lead.Scale.Maximum,
            "Team lead must be a signed area with explicitly named teams and a centered zero baseline.");
        Check(gold.Values[2] - gold.Average[2] == 2500 && lead.Values[2] == 2500 && lead.Scale?.Minimum <= 0, "Absolute team gold and the zero-based gold lead must use the same complete team frames.");
        var economyLeft = Field<ContentControl>("TeamGoldHost").TranslatePoint(new Point(), view);
        var economyRight = Field<ContentControl>("TeamLeadHost").TranslatePoint(new Point(), view);
        Check(economyRight.X > economyLeft.X && Math.Abs(economyRight.Y - economyLeft.Y) < 1, "Both economy graphs must be visible side by side.");
        Field<ContentControl>("LevelHost").BringIntoView(); window.UpdateLayout();
        var levels = Chart("LevelHost"); var experience = Chart("ExperienceHost");
        Check(levels.Stepped && levels.Scale?.Minimum == 1 && levels.Scale?.Maximum == 18 && levels.Values[2] == 6 && levels.Average[2] == 5, "Level curves must compare the selected player and opponent as steps on the real 1–18 scale.");
        Check(double.IsNaN(experience.Average[1]) && experience.Values[2] == 5000 && experience.Average[2] == 4800, "XP curves must retain both players' actual values and gaps for unavailable observations.");
        levels.InspectPoint(2); window.UpdateLayout();
        Check(levels.ReadoutBounds.Top > levels.PlotBounds.Bottom && levels.ReadoutText.Contains("Orianna"), "Timeline hover must remain outside the plot, with champion-specific values.");
        AccountGridChecks.Capture(window, "performance-progression-preview.png");
        Check(levels.PrimaryChampion == "Orianna" && levels.SecondaryChampion == "Syndra" && levels.PrimaryPortrait != null && levels.SecondaryPortrait != null,
            "Paired level/XP legends must identify both compared champions with real portraits.");
        Field<FrameworkElement>("BuildItems").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-loadout-icons-preview.png");
        Check(VisualChildren(Field<ItemsControl>("BuildItems")).OfType<PerformanceAssetIcon>().Any(i => i.HasImage) && VisualChildren(Field<ItemsControl>("BuildRunes")).OfType<PerformanceAssetIcon>().Count(i => i.HasImage) == 6,
            "Saved item/rune rows must display local artwork while unknown item IDs retain their fallback.");
        Field<FrameworkElement>("PurchasePanel").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-purchase-axis-preview.png");
        var purchases = (PurchaseTimeline)Field<ContentControl>("PurchaseTimelineHost").Content;
        Check(purchases.Entries.Any(e => e.PlayerId == 1) && purchases.Entries.Any(e => e.PlayerId == 6) && purchases.Entries.Count(e => e.Seconds == 31 && e.Item == 2003) == 2 && !purchases.Entries.Any(e => e.PlayerId == 2),
            "The two-player axis must retain same-second duplicate purchases and omit unrelated teammates.");
        var purchaseHit = purchases.HitBounds.First();
        purchases.ChooseAt(new Point(purchaseHit.Left + 18, purchaseHit.Top + 22)); window.UpdateLayout();
        var selectedPurchase = purchases.SelectedEntry;
        Check(selectedPurchase != null && Field<System.Windows.Controls.Slider>("Replay").Value == selectedPurchase.Seconds, "Choosing an item change must seek all match charts to its recorded timestamp.");
        purchases.ChooseAt(new Point(purchaseHit.Left + 18, purchaseHit.Top + 22)); window.UpdateLayout();
        Check(purchases.SelectedEntry != selectedPurchase, "Stacked starting items must remain individually browsable rather than being silently dropped.");
        Check(purchases.Entries.All(e => e.Kind == "ITEM_PURCHASED") && Field<ItemsControl>("PurchasePlayerItems").Items.Count >= 3,
            "The default axis must separate purchases from removals and expose every starting item in its expanded time window.");
        Field<ComboBox>("PurchaseMode").SelectedIndex = 1;
        Check(purchases.Entries.Any(e => e.Kind == "ITEM_SOLD") && purchases.Entries.Any(e => e.Kind == "ITEM_UNDO"), "All item changes must restore sales and undo without losing duplicates.");
        Field<System.Windows.Controls.Button>("PurchaseNext").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(purchases.FocusStart == 120 && purchases.FocusEnd == 240, "Purchase-window navigation must use the same two-minute interval for both players.");
        Field<System.Windows.Controls.Button>("PurchasePrevious").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        window.UpdateLayout();
        var purchaseCard = VisualChildren(Field<ItemsControl>("PurchasePlayerItems")).OfType<System.Windows.Controls.Button>().First();
        purchaseCard.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(purchases.SelectedEntry != null && Field<System.Windows.Controls.Slider>("Replay").Value == purchases.SelectedEntry.Seconds, "Expanded purchase cards must select the exact original transaction and synchronize the charts.");
        Field<ComboBox>("PurchaseMode").SelectedIndex = 0;
        Field<FrameworkElement>("PurchaseWindowPanel").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-purchase-window-preview.png");
        string[] lanes = { "LaneHost", "CsLaneHost", "XpLaneHost" };
        Field<ContentControl>("LaneHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-lane-preview.png");
        Check(lanes.All(n => Chart(n).Kind == PerformanceChartKind.Lead && Chart(n).Scale!.Minimum == -Chart(n).Scale!.Maximum), "Lane resource differences must use comparable signed-area grammar around zero.");
        Check(lanes.All(n => Chart(n).Values.Length == gold.Values.Length), "Gold, CS and XP must retain the same saved frame domain.");
        var lanePositions = lanes.Select(n => Field<ContentControl>(n).TranslatePoint(new Point(), view)).ToArray();
        Check(lanePositions[0].X < lanePositions[1].X && lanePositions[1].X < lanePositions[2].X && Math.Abs(lanePositions[0].Y - lanePositions[2].Y) < 1, "Lane gold, CS and XP must be directly comparable on one row.");
        var timeCharts = new[] { gold, lead, Chart("LaneHost"), Chart("CsLaneHost"), Chart("XpLaneHost"), levels, experience };
        Chart("XpLaneHost").InspectPoint(2); window.UpdateLayout();
        Check(timeCharts.All(c => c.SelectedIndex == 2) && Field<TextBlock>("GameTime").Text == "10:01", "A chart cursor must synchronize every timeline metric to the actual recorded frame.");
        Field<System.Windows.Controls.Slider>("Replay").Value = 605; window.UpdateLayout();
        Check(timeCharts.All(c => c.SelectedIndex == 2) && Field<TextBlock>("FrameStatus").Text.Contains("sampled at 10:01"), "The common slider must select the preceding recorded frame across all charts.");
        Check(((GameplayCard)Field<ContentControl>("Early10").Content).Value.Contains("500") && ((GameplayCard)Field<ContentControl>("Early10").Content).Detail.Contains("XP"), "Early checkpoints must show all three comparisons together.");
        foreach (string field in new[] { "PlayerBars", "GoldBars", "VisionBars" })
        {
            var bars = Field<ItemsControl>(field); bars.BringIntoView(); window.UpdateLayout();
            Check(bars.Items.Count == 10, "Every metric panel must include both teams.");
            var tracks = VisualChildren(bars).OfType<System.Windows.Controls.ProgressBar>().ToArray();
            var rowPortraits = VisualChildren(bars).OfType<ChampionPortrait>().ToArray();
            Check(rowPortraits.Count(p => p.HasImage) == 10 && rowPortraits.All(p => p.ActualWidth == 20 && p.ActualHeight == 20), "All-player portraits must load and respect compact DataTemplate dimensions.");
            foreach (var portrait in rowPortraits)
            {
                var rowGrid = (Grid)System.Windows.Media.VisualTreeHelper.GetParent(portrait);
                var label = rowGrid.Children.OfType<TextBlock>().First(t => Grid.GetColumn(t) == 1);
                Check(portrait.TranslatePoint(new Point(portrait.ActualWidth, 0), bars).X + 1 <= label.TranslatePoint(new Point(), bars).X,
                    "Champion artwork must not overlap player metric labels at minimum width.");
            }
            Check(tracks.Length == 10 && tracks.All(bar => bar.ActualWidth > 80 && bar.Value > 0 && bar.Maximum >= bar.Value), "Small comparison bars must have visible shared tracks at minimum width.");
        }
        Field<ItemsControl>("PlayerBars").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-players-preview.png");
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 1; window.UpdateLayout();
        Check(Field<TextBlock>("PlayerContext").Text.Contains("Top") && Field<TextBlock>("DetailTitle").Text.Contains("Gnar") && !Field<TextBlock>("DetailTitle").Text.Contains("Orianna"), "The title, context, analysis and charts must follow the inspected player, not keep the account owner's champion in the header.");
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 4; window.UpdateLayout();
        var roleCards = Field<ItemsControl>("GameplayCards").Items.Cast<GameplayCard>().ToArray();
        Check(Field<TextBlock>("RoleFocus").Text.Contains("Vision") && roleCards[0].Title == "Vision / min" && roleCards.All(c => c.Title != "Farm / min"), "Support review must prioritize vision, participation and protection.");
        Field<ScrollViewer>("ReviewScroll").ScrollToTop(); window.UpdateLayout();
        Check(VisualChildren(Field<ItemsControl>("GameplayCards")).OfType<TextBlock>().Where(t => t.Text.Length > 40).All(t => t.TextWrapping == TextWrapping.Wrap && t.ActualWidth < 310), "Role summaries must wrap within their own column instead of overlapping adjacent cards.");
        AccountGridChecks.Capture(window, "performance-support-preview.png");
        Field<System.Windows.Controls.Button>("ResetPlayer").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Field<ComboBox>("ReviewPlayer").SelectedIndex == 0 && Field<TextBlock>("DetailTitle").Text.Contains("Orianna"), "Return to my champion must restore the account's context.");
        Check(Field<DataGrid>("PhaseGrid").Items.Count == 3 && Field<ItemsControl>("ReviewMoments").Items.Count > 0, "Gameplay analysis must expose phases and timestamped review links from saved events.");
        AnalyticsScrollChecks.Review(window, view);
        var moments = Field<ItemsControl>("ReviewMoments"); moments.BringIntoView(); window.UpdateLayout();
        var momentButton = VisualChildren(moments).OfType<System.Windows.Controls.Button>().First();
        int target = ((ReviewMoment)momentButton.Tag).Seconds;
        momentButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Field<System.Windows.Controls.Slider>("Replay").Value == target && Field<ComboBox>("EventWindow").SelectedIndex == 4, "A review moment must jump the charts and event window to its real timestamp.");
        Check(Field<Expander>("MomentExplorer").IsExpanded && Field<TextBlock>("ContextTitle").Text.Length > 0, "Clicking a moment must reveal its event sequence and measured evidence.");
        Field<ComboBox>("EventWindow").SelectedIndex = 0;
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 0;
        Field<ComboBox>("EventKind").SelectedItem = "Key events"; Field<System.Windows.Controls.CheckBox>("OnlyPlayer").IsChecked = false;
        Field<Expander>("EventLog").IsExpanded = true;
        Field<ListBox>("Events").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-objective-events-preview.png");
        Check(VisualChildren(Field<ListBox>("Events")).OfType<MatchEventIcon>().Any(i => i.IconKind == "Dragon") && VisualChildren(Field<ListBox>("Events")).OfType<ChampionPortrait>().Any(i => i.HasImage),
            "The key event feed must show recognizable objective symbols and the acting champions.");
        Field<ComboBox>("EventKind").SelectedItem = "Combat"; Field<System.Windows.Controls.CheckBox>("OnlyPlayer").IsChecked = true;
        Check(Field<ListBox>("Events").Items.Count == 2, "Player combat filters must include deaths and assists.");
        Field<ComboBox>("EventWindow").SelectedIndex = 3;
        Check(Field<ListBox>("Events").Items.Count == 0, "Late-game filters cannot include early kills.");
        Field<ComboBox>("EventWindow").SelectedIndex = 0; Field<ComboBox>("EventKind").SelectedItem = "Items";
        var itemRows = Field<ListBox>("Events").Items.Cast<object>().Select(e => e.ToString() ?? "").ToArray();
        Check(itemRows.Length == 7 && itemRows.Any(e => e.Contains("bought", StringComparison.Ordinal)) && itemRows.Any(e => e.Contains("sold", StringComparison.Ordinal)) && itemRows.Any(e => e.Contains("undid", StringComparison.Ordinal)),
            "All recorded purchases, sales and undo events must remain available on the flat page after adding starting-item fixtures.");
        Field<ListBox>("Events").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-events-preview.png");
        Check(VisualChildren(Field<ListBox>("Events")).OfType<PerformanceAssetIcon>().Any(i => i.HasImage), "Item event rows must use cached item artwork.");
        var fullEventButton = VisualChildren(Field<ListBox>("Events")).OfType<System.Windows.Controls.Button>().First();
        fullEventButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Field<System.Windows.Controls.Slider>("Replay").Value == (int)fullEventButton.Tag.GetType().GetProperty("Seconds")!.GetValue(fullEventButton.Tag)!, "Event cards must seek their exact recorded timestamp after icon loading.");
        Field<System.Windows.Controls.TextBox>("MatchSearch").Text = "Ahri"; view.FlushLibrarySearch();
        Check(matches.Items.Count == 10, "The history must search imported champions locally.");
        matches.SelectedIndex = 0; string filteredMatch = ((PerformanceMatch)matches.SelectedItem).Id;
        matches.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, System.Windows.Input.Key.Enter)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        Field<System.Windows.Controls.Button>("BackToHistory").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Field<System.Windows.Controls.TextBox>("MatchSearch").Text == "Ahri" && matches.Items.Count == 10 && ((PerformanceMatch)matches.SelectedItem).Id == filteredMatch,
            "Opening a filtered game and returning must preserve search, results and the selected match.");
        Field<System.Windows.Controls.TextBox>("MatchSearch").Text = ""; view.FlushLibrarySearch(); Field<ComboBox>("MatchOutcome").SelectedIndex = 1;
        Check(matches.Items.Count == 14, "Result filters must use the account's win/loss result.");
        Field<ComboBox>("MatchOutcome").SelectedIndex = 0; matches.SelectedIndex = 19;
        matches.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, System.Windows.Input.Key.Enter)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }); window.UpdateLayout();
        Check(Field<FrameworkElement>("ReviewPanel").IsVisible && Field<TextBlock>("DetailTitle").Text.Contains("Ahri"), "Enter on a filtered history row must open that exact game.");
        Check(Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled && Field<System.Windows.Controls.Button>("LoadTimeline").Content.ToString() == "Complete match analysis" && view.FindName("EnrichMatch") == null, "Missing/legacy analysis must use one understandable selected-game action.");
        workspace.SelectedItem = view.FindName("PicksTab"); window.UpdateLayout();
        Check(Field<FrameworkElement>("QueueFilter").Visibility == Visibility.Collapsed && Field<FrameworkElement>("RoleFilter").Visibility == Visibility.Collapsed && Field<FrameworkElement>("ChampionFilter").Visibility == Visibility.Collapsed, "The advisor must hide unrelated overview filters.");
        var picks = Field<DataGrid>("PickGrid");
        Check(picks.Items.Count == 2 && Field<TextBlock>("PickSummary").Text.Contains("20 eligible"), "Pick recommendations must retain their own queue/role context.");
        Field<ComboBox>("PickEnemy").SelectedItem = "Zed";
        Check(picks.Items.Cast<PickRecommendation>().Any(p => p.MatchupGames == 0) && picks.Items.Cast<PickRecommendation>().Any(p => p.MatchupGames == 10), "Missing matchup data cannot be invented.");
        Field<ScrollViewer>("PicksScroll").ScrollToTop(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-picks-preview.png");
        var range = Field<ContentControl>("PickIntervalHost").TranslatePoint(new Point(), view);
        var table = picks.TranslatePoint(new Point(), view);
        Check(table.X > range.X, "Pick evidence must sit beside its uncertainty chart.");
        Field<ComboBox>("PickRole").SelectedItem = "TOP";
        Check(picks.Items.Count == 0 && Field<TextBlock>("PickSummary").Text.Contains("No eligible"), "Unknown role history cannot borrow results from another role.");
        Field<ComboBox>("PickRole").SelectedItem = "MIDDLE";
        workspace.SelectedItem = view.FindName("OverviewTab");
        Check(Field<FrameworkElement>("QueueFilter").Visibility == Visibility.Visible, "Overview filters must return when leaving the advisor.");
        Field<ComboBox>("Champion").SelectedItem = "Ahri";
        Check(champions.Items.Count == 1 && picks.Items.Count == 2, "Champion filtering must not silently restrict the pick shortlist.");
        Field<ComboBox>("Champion").SelectedIndex = 0; Field<ComboBox>("Queue").SelectedIndex = 2;
        Check(matches.Items.Count == 0 && summary.Text.Contains("No imported"), "Empty filters must produce an empty library.");
        Field<ComboBox>("Queue").SelectedIndex = 0;
        foreach (string name in new[] { "OverviewScroll", "ReviewScroll", "PicksScroll" }) Check(Field<ScrollViewer>(name).ScrollableWidth <= 1, "Flat analytics must not overflow horizontally: " + name);
        Check(view.ActualWidth <= window.ActualWidth, "Analytics must fit at the minimum window size.");
        CheckContextExplorer(view, window);
        double oldWidth = window.Width, oldHeight = window.Height, oldMinWidth = window.MinWidth, oldMinHeight = window.MinHeight;
        Check(System.Windows.Shell.WindowChrome.GetWindowChrome(window)?.ResizeBorderThickness.Left >= 7 && window.ResizeMode == ResizeMode.CanResize,
            "The borderless app must expose native resize hit regions.");
        var nativeWindow = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        Check(GetWindowRect(nativeWindow, out var nativeRect), "The shown window must have native bounds.");
        IntPtr At(int x, int y) => new((x & 0xffff) | ((y & 0xffff) << 16));
        Check(SendMessage(nativeWindow, 0x84, IntPtr.Zero, At(nativeRect.Left + 2, (nativeRect.Top + nativeRect.Bottom) / 2)).ToInt32() == 10,
            "The native left edge must return HTLEFT for real mouse resizing.");
        // Hosted Windows may expose only a 1024×768 desktop, whose native
        // maximum tracking size clamps larger Width/Height assignments. Minimum
        // size wins that constraint, allowing a real off-screen large layout.
        // Native resizing was independently verified above with WM_NCHITTEST.
        window.MinWidth = 1500; window.MinHeight = 950;
        window.Width = 1500; window.Height = 950; window.UpdateLayout();
        workspace.SelectedItem = view.FindName("ReviewTab"); matches.SelectedIndex = 0;
        // Re-open from the library if the prior empty filter returned to browsing.
        Field<System.Windows.Controls.Button>("BackToHistory").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
        matches.SelectedIndex = 0; matches.ScrollIntoView(matches.SelectedItem); window.UpdateLayout();
        var resizedRow = (DataGridRow)matches.ItemContainerGenerator.ContainerFromItem(matches.SelectedItem);
        VisualChildren(resizedRow).OfType<System.Windows.Controls.Button>().First(b => b.Content?.ToString() == "Review →").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Field<ContentControl>("LevelHost").BringIntoView(); window.UpdateLayout();
        // PlotBounds is retained by OnRender, so inspect it after the render pass.
        AccountGridChecks.Capture(window, "performance-resized-preview.png");
        Console.WriteLine($"Resized analytics: window {window.ActualWidth:F0}×{window.ActualHeight:F0}, plot {Chart("LevelHost").PlotBounds.Width:F0}, horizontal scroll {Field<ScrollViewer>("ReviewScroll").ScrollableWidth:F0}.");
        Check(Field<ScrollViewer>("ReviewScroll").ScrollableWidth <= 1 && Chart("LevelHost").PlotBounds.Width > 400, "Enlarging the app must increase usable chart space without horizontal overflow.");
        window.MinWidth = oldMinWidth; window.MinHeight = oldMinHeight;
        var maximize = (System.Windows.Controls.Button)window.FindName("btnMaximize");
        maximize.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
        Check(window.WindowState == WindowState.Maximized, "Maximize must work in the custom title bar.");
        maximize.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); window.UpdateLayout();
        Check(window.WindowState == WindowState.Normal, "Maximize must restore the normal window.");
        window.Width = oldWidth; window.Height = oldHeight; window.UpdateLayout();
        Console.WriteLine("Analytics review UI passed: browsable match history, one analysis download, clear selected-player context, role priorities, linked gameplay moments, level/XP comparisons and non-obscuring chart readouts.");
    }
    private static void CheckContextExplorer(PerformanceView view, MainWindow window)
    {
        T Field<T>(string name) => (T)view.FindName(name);
        PerformanceChart Chart(string name) => (PerformanceChart)Field<ContentControl>(name).Content;
        view.ShowFixture(new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" }, ContextFixture());
        Field<TabControl>("Workspace").SelectedItem = view.FindName("ReviewTab");
        var matches = Field<DataGrid>("Matches"); matches.SelectedIndex = 0;
        matches.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, System.Windows.Input.Key.Enter)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }); window.UpdateLayout();
        var menu = Field<ComboBox>("ContextMomentMenu");
        Check(menu.Items.Count >= 7, "The context view must include positive/negative, team, level, farming and combat-to-objective evidence.");
        Field<Expander>("MomentExplorer").IsExpanded = true;
        var setback = menu.Items.Cast<ReviewMoment>().Single(m => m.Kind == "Gold setback"); menu.SelectedItem = setback;
        Field<ContentControl>("EventTimelineHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-context-timeline-preview.png");
        var atlas = (EventTimeline)Field<ContentControl>("EventTimelineHost").Content;
        Check(atlas.RangeStart == 540 && atlas.RangeEnd == 601 && atlas.DisplayedHighlightCount == menu.Items.Count && atlas.ClusterCount > 5 && atlas.PlotBounds.Width > 600,
            "The time atlas must render important moments, real event clusters and the measured interval together.");
        Check(atlas.MultiHighlightBounds.Length > 0, "Nearby important moments must form numbered, accessible clusters.");
        var cluster = atlas.MultiHighlightBounds[0]; var clusterPoint = new Point(cluster.Left + cluster.Width / 2, cluster.Top + cluster.Height / 2);
        atlas.ChooseAt(clusterPoint); string firstHighlight = Field<TextBlock>("ContextTitle").Text;
        atlas.ChooseAt(clusterPoint);
        Check(Field<TextBlock>("ContextTitle").Text != firstHighlight, "Repeated clicks must cycle the important moments in a shared marker rather than hide lower-priority highlights.");
        menu.SelectedItem = setback;
        var gold = Field<DataGrid>("ContextResources").Items.Cast<ResourceChange>().Single(r => r.Metric == "Gold earned");
        Check(gold.PlayerGain == 350 && gold.OpponentGain == 1230 && gold.Change == -880 && Field<TextBlock>("ContextPlayerGold").Text == "+350" && Field<TextBlock>("ContextOpponentGold").Text == "+1230" && Field<TextBlock>("ContextGoldChange").Text == "-880",
            "The inspector must show gaining actual gold while losing relative gold, rather than inventing a gold loss.");
        Check(Field<TextBlock>("ContextSampleInfo").Text.Contains("09:00") && Field<TextBlock>("ContextSampleInfo").Text.Contains("10:01"), "Exact observed snapshot bounds must be visible.");
        Field<Border>("ContextSummary").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-context-summary-preview.png");
        Check(Field<ChampionPortrait>("ContextPlayerPortrait").Champion == "Camille" && Field<ChampionPortrait>("ContextOpponentPortrait").Champion == "Darius" && Field<ChampionPortrait>("ContextPlayerPortrait").HasImage && Field<ChampionPortrait>("ContextOpponentPortrait").HasImage,
            "The compared gold columns must identify both champions with portraits matching their labels.");
        Check(Field<TextBlock>("ContextAnalysisWindow").Text == "09:00 – 10:01" && Field<TextBlock>("ContextEventWindow").Text == "08:00 – 11:01" && Field<TextBlock>("ContextGoldSamples").Text.Contains("09:00"),
            "Analysis, surrounding-event and resource-sample time ranges must remain separately labelled.");
        var summaryNumbers = new[] { "ContextPlayerGold", "ContextOpponentGold", "ContextGoldChange" }.Select(n => Field<TextBlock>(n)).ToArray();
        var summaryPoints = summaryNumbers.Select(n => n.TranslatePoint(new Point(), Field<Grid>("ContextGoldSummary"))).ToArray();
        Check(summaryPoints[0].X < summaryPoints[1].X && summaryPoints[1].X < summaryPoints[2].X && summaryPoints.All(p => Math.Abs(p.Y - summaryPoints[0].Y) < 1),
            "Gold values must share one aligned row with distinct player/opponent/change columns.");
        Check(summaryNumbers.All(n => n.ActualWidth >= n.DesiredSize.Width - 1) && Field<Border>("ContextHelpPanel").Visibility == Visibility.Collapsed,
            "The summary must fit at minimum width and keep explanatory prose out of the default reading path.");
        Field<System.Windows.Controls.Button>("ContextHelpButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Field<Border>("ContextHelpPanel").Visibility == Visibility.Visible, "The reading guide must remain accessible on demand.");
        Field<System.Windows.Controls.Button>("ContextHelpButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        string[] zoom = { "ContextGoldHost", "ContextCsHost", "ContextXpHost" };
        Field<ContentControl>("ContextGoldHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-context-evidence-preview.png");
        Check(zoom.All(n => Chart(n).XValues.Length >= 3 && Chart(n).XValues.First() >= 8 && Chart(n).XValues.Last() <= 12 && Chart(n).HighlightBounds.HasValue),
            "Three zoomed resource graphs must share the selected context's real times and render its highlighted interval.");
        Check(Chart("ContextCsHost").Scale?.Minimum == -1 && Chart("ContextCsHost").Scale?.Maximum == 1 && Chart("ContextCsHost").Scale?.Step == 1,
            "A flat zero CS difference must use a centered integer axis rather than fractional CS labels.");
        Check(new[] { "TeamGoldHost", "TeamLeadHost", "LaneHost", "CsLaneHost", "XpLaneHost", "LevelHost", "ExperienceHost" }.All(n => Chart(n).HighlightStart == 9 && Chart(n).HighlightEnd == 601 / 60.0),
            "The analysis interval must also be highlighted on every full-match graph.");
        Field<ComboBox>("ContextScope").SelectedIndex = 2;
        Field<ContentControl>("EventTimelineHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-context-density-preview.png");
        Check(atlas.Events.Length >= 5000 && atlas.ClusterCount < 900, "Dense timelines must retain all source events while drawing bounded clusters instead of thousands of elements.");
        var rows = Field<ListBox>("ContextEvents"); rows.BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-context-events-preview.png");
        Check(rows.Items.Count > 200 && VisualChildren(rows).OfType<ListBoxItem>().Count() < 80, "The chronological context feed must virtualize dense surrounding events.");
        var eventButton = VisualChildren(rows).OfType<System.Windows.Controls.Button>().First(); int eventTime = (int)eventButton.Tag;
        eventButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Field<System.Windows.Controls.Slider>("Replay").Value == eventTime && atlas.CursorSeconds == eventTime, "Clicking an event must synchronize the common graph cursor without losing the analysis window.");
        Field<ComboBox>("ContextCategory").SelectedItem = "Items";
        Check(rows.Items.Count == 3, "The item context filter must include the pair's recorded purchases.");
        Field<ComboBox>("ContextCategory").SelectedIndex = 0;
        Field<ContentControl>("EventTimelineHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-context-atlas-preview.png");
        Check(atlas.ChooseAt(atlas.HitBounds[0].TopLeft + new Vector(2, 2)) && Field<Expander>("MomentExplorer").IsExpanded,
            "The native timeline's hit targets must open real moment context.");
        atlas.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, System.Windows.Input.Key.Home)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        Check(Field<System.Windows.Controls.Slider>("Replay").Value == atlas.Events.Select(e => e.Seconds).Concat(atlas.Moments.Select(m => m.Seconds)).Min(), "Keyboard navigation must use actual event/highlight times.");
        Check(atlas.ChooseAt(new Point(atlas.PlotBounds.Left + 20, atlas.PlotBounds.Top + 2)) && Field<TextBlock>("ContextTitle").Text == "Event context",
            "Quiet parts of the atlas must also open time context, without requiring an event marker.");
        Field<Expander>("MomentExplorer").IsExpanded = false;
        Check(Chart("LaneHost").HighlightStart == null, "Closing the inspector must clear unexplained analysis shading.");
        Field<Expander>("MomentExplorer").IsExpanded = true;
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 5; window.UpdateLayout();
        Check(Field<TextBlock>("DetailTitle").Text.Contains("Darius") && Field<TextBlock>("ContextSampleInfo").Text.Contains("Darius minus Camille"), "Switching the inspected side must rebuild context and reverse its comparison consistently.");
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 0;
        Field<ComboBox>("ContextScope").SelectedIndex = 0; Field<Expander>("MomentExplorer").IsExpanded = false;
        Console.WriteLine("Event context UI passed: optional explorer, real linked windows, before/after evidence, three zoomed graphs, important markers, 5,000+ retained events with bounded rendering, virtualized feed, filters, keyboard and side changes.");
    }

    private static PerformanceHistory ContextFixture()
    {
        var history = Fixture(); var match = history.Games["EUW1_1"];
        match.Seconds = 1800; match.Own.Champion = "Camille"; match.Own.Role = "TOP"; match.Players[1].Role = "MIDDLE";
        match.Players[5].Champion = "Darius"; match.Players[5].Role = "TOP"; match.Players[6].Role = "MIDDLE";
        history.Games = new() { [match.Id] = match }; history.Timelines.Clear();
        var timeline = new PerformanceTimeline { DetailVersion = 2 };
        for (int minute = 0; minute <= 30; minute++)
        {
            var frame = new ReviewFrame { Seconds = minute == 10 ? 601 : minute * 60, BlueGold = 5000 + minute * 1700 + (minute >= 18 ? 600 : 0), RedGold = 5000 + minute * 1650 + (minute >= 10 ? 3000 : 0),
                Players = match.Players.Select(p => new ReviewPlayerFrame { Id = p.Id, Gold = 1000 + minute * 330, Cs = minute * 7, Xp = minute * 430, Level = Math.Min(18, 1 + minute / 2) }).ToList() };
            var own = frame.Players[0]; var enemy = frame.Players[5];
            own.Gold = 1000 + minute * 350 + (minute >= 18 ? 600 : 0); enemy.Gold += minute >= 10 ? 900 : 0;
            own.Cs = minute <= 12 ? minute * 7 : minute <= 14 ? 84 : 84 + (minute - 14) * 7;
            own.Xp = minute * 420; enemy.Level = Math.Min(18, 1 + minute / 2 + (minute >= 6 ? 2 : 0));
            timeline.Frames.Add(frame);
        }
        timeline.Plays.AddRange(new[] {
            new ReviewEvent { Seconds = 590, Kind = "CHAMPION_KILL", Actor = 6, Victim = 1, Team = 200, Assists = new() { 7 } },
            new ReviewEvent { Seconds = 610, Kind = "ITEM_PURCHASED", Actor = 1, Team = 100, Item = 3078 },
            new ReviewEvent { Seconds = 611, Kind = "ITEM_PURCHASED", Actor = 1, Team = 100, Item = 2003 },
            new ReviewEvent { Seconds = 620, Kind = "ITEM_PURCHASED", Actor = 6, Team = 200, Item = 3047 },
            new ReviewEvent { Seconds = 640, Kind = "ELITE_MONSTER_KILL", Actor = 7, Team = 200, Detail = "DRAGON INFERNAL" },
            new ReviewEvent { Seconds = 1030, Kind = "CHAMPION_KILL", Actor = 1, Victim = 6, Team = 100, Assists = new() { 5 } },
            new ReviewEvent { Seconds = 1090, Kind = "BUILDING_KILL", Actor = 2, Team = 100, Detail = "TOP outer tower" }
        });
        for (int i = 0; i < 5000; i++) timeline.Plays.Add(new() { Seconds = 60 + i * 1680 / 5000, Kind = i % 4 == 0 ? "WARD_KILL" : "WARD_PLACED", Actor = i % 10 + 1, Team = i % 10 < 5 ? 100 : 200, Detail = "YELLOW_TRINKET" });
        timeline.Plays = timeline.Plays.OrderBy(p => p.Seconds).ToList(); history.Timelines[match.Id] = timeline;
        return history;
    }

    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var nested in VisualChildren(child)) yield return nested;
        }
    }

    private static PerformanceHistory Fixture()
    {
        var history = new PerformanceHistory { Puuid = "fixture" };
        string[] roles = { "MIDDLE", "TOP", "JUNGLE", "BOTTOM", "UTILITY" };
        string[] champions = { "", "Gnar", "Lillia", "Jinx", "Lulu", "", "Renekton", "LeeSin", "Caitlyn", "Nautilus" };
        for (int i = 1; i <= 20; i++)
        {
            var match = new PerformanceMatch { DetailVersion = i == 20 ? 0 : 2, Id = "EUW1_" + i, Queue = 420, OwnId = 1, Seconds = i == 1 ? 3900 : 1800, Patch = "16.23", Started = DateTimeOffset.UtcNow.AddDays(-i).ToUnixTimeSeconds() };
            match.Players = Enumerable.Range(1, 10).Select(p => new PerformancePlayer { Id = p, Team = p <= 5 ? 100 : 200, Puuid = p == 1 ? "fixture" : "player-" + p,
                Name = "Player" + p + "#TEST", Champion = p == 1 ? i % 2 == 0 ? "Ahri" : "Orianna" : p == 6 ? i % 2 == 0 ? "Zed" : "Syndra" : champions[p - 1], Role = roles[(p - 1) % 5],
                Win = p <= 5 ? i % 3 != 0 : i % 3 == 0, Cs = 170 + i + p, Damage = 18000 + i * 100 + p * 500, Gold = 11000 + p * 320, Vision = 15 + p,
                Kills = 4, Deaths = 2, Assists = 8, PhysicalDamage = 3000, MagicDamage = 15000, TrueDamage = 500, DamageTaken = i == 20 ? null : 12000 + p * 500,
                ObjectiveDamage = 3000, TurretDamage = 1000, Healing = 0, Shielding = 200, WardsPlaced = 12, WardsKilled = 4, ControlWards = 2,
                DeadSeconds = 43, CcSeconds = 20, Level = 16, Spell1 = 4, Spell2 = 14, Items = new() { 3020, 6655 }, Runes = new() { 8112, 8126, 8106, 8226, 8210, 8237 } }).ToList();
            match.Objectives.Add("Blue team: 3 dragons · 1 baron · 7 towers"); match.Objectives.Add("Red team: 1 dragon · 0 barons · 3 towers");
            history.Games[match.Id] = match;
            var timeline = new PerformanceTimeline { DetailVersion = i == 20 ? 0 : 2, Lane = new() { new() { Minute = 10, Seconds = 601, Gold = 500, Cs = 8, Xp = 200 }, new() { Minute = 15, Seconds = 900, Gold = 750, Cs = 12, Xp = 300 } },
                Events = new() { "10:03 Orianna · killed Syndra" }, Status = "Compared with the unique opponent on the same role." };
            if (i != 20)
            {
                for (int minute = 0; minute <= match.Seconds / 60; minute += 5)
                {
                    var frame = new ReviewFrame { Seconds = minute == 10 ? 601 : minute * 60, BlueGold = 5 * (1000 + minute * 400), RedGold = 5 * (1000 + minute * 350),
                        Players = Enumerable.Range(1, 10).Select(p => new ReviewPlayerFrame { Id = p, Gold = 1000 + minute * (p <= 5 ? 400 : 350), Cs = minute * (p <= 5 ? 8 : 7), Xp = minute == 5 && p == 6 ? null : minute * (p <= 5 ? 500 : 480), Level = Math.Min(18, 1 + minute / 2 - (p > 5 && minute >= 10 ? 1 : 0)) }).ToList() };
                    timeline.Frames.Add(frame);
                }
                timeline.Plays.AddRange(new[] {
                    new ReviewEvent { Seconds = 30, Kind = "ITEM_PURCHASED", Actor = 1, Item = 1056 },
                    new ReviewEvent { Seconds = 31, Kind = "ITEM_PURCHASED", Actor = 1, Item = 2003 },
                    new ReviewEvent { Seconds = 31, Kind = "ITEM_PURCHASED", Actor = 1, Item = 2003 },
                    new ReviewEvent { Seconds = 300, Kind = "ITEM_PURCHASED", Actor = 1, Item = 1001 },
                    new ReviewEvent { Seconds = 30, Kind = "ITEM_PURCHASED", Actor = 6, Item = 1056 },
                    new ReviewEvent { Seconds = 35, Kind = "ITEM_PURCHASED", Actor = 6, Item = 2003 },
                    new ReviewEvent { Seconds = 390, Kind = "ITEM_PURCHASED", Actor = 6, Item = 1001 },
                    new ReviewEvent { Seconds = 660, Kind = "ITEM_PURCHASED", Actor = 6, Item = 3108 },
                    new ReviewEvent { Seconds = 1200, Kind = "ITEM_PURCHASED", Actor = 6, Item = 3020 },
                    new ReviewEvent { Seconds = 603, Kind = "CHAMPION_KILL", Actor = 1, Victim = 6, Team = 100, Assists = new() { 3 } },
                    new ReviewEvent { Seconds = 720, Kind = "CHAMPION_KILL", Actor = 6, Victim = 1, Team = 200, Assists = new() { 7 } },
                    new ReviewEvent { Seconds = 610, Kind = "ITEM_PURCHASED", Actor = 1, Item = 3020 },
                    new ReviewEvent { Seconds = 611, Kind = "ITEM_PURCHASED", Actor = 2, Item = 3071 },
                    new ReviewEvent { Seconds = 800, Kind = "ITEM_SOLD", Actor = 1, Item = 1056 },
                    new ReviewEvent { Seconds = 801, Kind = "ITEM_UNDO", Actor = 1, BeforeItem = 3020, Item = 0 },
                    new ReviewEvent { Seconds = 900, Kind = "ELITE_MONSTER_KILL", Actor = 6, Team = 200, Detail = "DRAGON · INFERNAL" },
                    new ReviewEvent { Seconds = 1000, Kind = "WARD_PLACED", Actor = 1, Team = 100, Detail = "YELLOW_TRINKET" },
                    new ReviewEvent { Seconds = 1100, Kind = "SKILL_LEVEL_UP", Actor = 1, Skill = 4 }
                });
                timeline.Plays = timeline.Plays.OrderBy(p => p.Seconds).ToList();
            }
            history.Timelines[match.Id] = timeline;
        }
        return history;
    }
}
