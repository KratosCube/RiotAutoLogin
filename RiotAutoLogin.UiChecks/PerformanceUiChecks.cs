using RiotAutoLogin;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using System.Windows;
using System.Windows.Controls;
using TabControl = System.Windows.Controls.TabControl;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using ListBox = System.Windows.Controls.ListBox;
using Point = System.Windows.Point;

internal static class PerformanceUiChecks
{
    private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static void Run(MainWindow window, TabControl tabs)
    {
        var host = (ContentControl)window.FindName("performanceHost");
        Check(host.Content == null, "Analytics must stay lazy during startup.");
        tabs.SelectedItem = window.FindName("PerformanceTab"); window.UpdateLayout();
        if (host.Content is not PerformanceView view) throw new Exception("Analytics navigation did not create its page.");
        T Field<T>(string name) => (T)view.FindName(name);
        PerformanceChart Chart(string name) => (PerformanceChart)Field<ContentControl>(name).Content;
        view.ShowFixture(new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" }, Fixture()); window.UpdateLayout();
        var workspace = Field<TabControl>("Workspace"); var matches = Field<ComboBox>("Matches");
        var summary = Field<TextBlock>("Summary"); var champions = Field<DataGrid>("ChampionGrid");
        Check(summary.Text.Contains("20 games") && matches.Items.Count == 20 && champions.Items.Count == 2, "Saved history must populate all flat workspaces.");
        Check(Field<TextBlock>("Comparison").Visibility == Visibility.Visible, "Period comparison must be visible without opening another control.");
        string[] trends = { "TrendHost", "DamageTrendHost", "VisionTrendHost", "KpTrendHost", "KdaTrendHost", "WinTrendHost" };
        var trendCharts = trends.Select(Chart).ToArray();
        AccountGridChecks.Capture(window, "performance-overview-preview.png");
        Check(trendCharts.All(c => c.IsVisible && c.Values.Length == 20 && c.PlotBounds.Width > 100), "All six overview graphs must exist together with readable plot areas.");
        Check(Chart("WinTrendHost").Scale?.Minimum == 0 && Chart("WinTrendHost").Scale?.Maximum == 100, "Win-rate axes must stay at 0–100 percent.");
        Check(Chart("KpTrendHost").Scale?.Maximum == 100, "KP must retain a percent scale.");
        var overview = Field<ScrollViewer>("OverviewScroll");
        var bounds = trendCharts.Select(c => c.TransformToAncestor(overview).TransformBounds(new Rect(c.RenderSize))).ToArray();
        Check(bounds[0].Left < bounds[1].Left && bounds[1].Left < bounds[2].Left && Math.Abs(bounds[0].Top - bounds[2].Top) < 1,
            "The first three metrics must be side by side, not hidden behind a metric selector.");
        Check(bounds.Take(3).All(b => b.Bottom <= overview.ActualHeight + 1), "The first chart row must retain bottom axes at minimum window size.");
        Check(bounds[3].Top > bounds[0].Bottom && Math.Abs(bounds[3].Top - bounds[5].Top) < 1, "The remaining metrics must form a second aligned row.");
        trendCharts[1].InspectPoint(7); window.UpdateLayout();
        Check(trendCharts.All(c => c.SelectedIndex == 7), "Hovering a metric must inspect the same game across all six charts.");
        void ChartKey(System.Windows.Input.Key key) => trendCharts[0].RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        ChartKey(System.Windows.Input.Key.Home); ChartKey(System.Windows.Input.Key.Right);
        Check(trendCharts.All(c => c.SelectedIndex == 1), "Keyboard comparison must keep every chart on the same chronological game.");
        ChartKey(System.Windows.Input.Key.Enter); window.UpdateLayout();
        Check(workspace.SelectedItem == view.FindName("ReviewTab") && ((PerformanceMatch)matches.SelectedItem).Id == "EUW1_19", "Enter must open the keyboard-selected game.");
        workspace.SelectedItem = view.FindName("OverviewTab"); trendCharts[0].SelectPoint(2, true); window.UpdateLayout();
        Check(((PerformanceMatch)matches.SelectedItem).Id == "EUW1_18", "Clicking a chart must open the exact selected game.");
        matches.SelectedIndex = 0; window.UpdateLayout();
        Check(VisualChildren(view).OfType<TabControl>().Count() == 1, "Match review must have no nested tab navigation.");
        Check(Field<DataGrid>("BlueTeam").Items.Count == 5 && Field<DataGrid>("RedTeam").Items.Count == 5 && Field<TextBlock>("DetailStats").Text.Contains("65:00"), "Both teams and the selected match must remain available on the same page.");
        Check(Field<TextBlock>("BuildDetails").Text.Contains("3020") && Field<DataGrid>("ReviewStats").Items.Count >= 15, "Loadout and detailed metrics must be present without opening a subtab.");
        Check(!Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled, "Opening enriched saved data must not request the timeline again.");
        Field<ContentControl>("TeamGoldHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-economy-preview.png");
        var gold = Chart("TeamGoldHost"); var lead = Chart("TeamLeadHost");
        Check(gold.Values[2] - gold.Average[2] == 2500 && lead.Values[2] == 2500 && lead.Scale?.Minimum <= 0, "Absolute team gold and the zero-based gold lead must use the same complete team frames.");
        var economyLeft = Field<ContentControl>("TeamGoldHost").TranslatePoint(new Point(), view);
        var economyRight = Field<ContentControl>("TeamLeadHost").TranslatePoint(new Point(), view);
        Check(economyRight.X > economyLeft.X && Math.Abs(economyRight.Y - economyLeft.Y) < 1, "Both economy graphs must be visible side by side.");
        string[] lanes = { "LaneHost", "CsLaneHost", "XpLaneHost" };
        Field<ContentControl>("LaneHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-lane-preview.png");
        Check(lanes.All(n => Chart(n).Values.Length == gold.Values.Length), "Gold, CS and XP must retain the same saved frame domain.");
        var lanePositions = lanes.Select(n => Field<ContentControl>(n).TranslatePoint(new Point(), view)).ToArray();
        Check(lanePositions[0].X < lanePositions[1].X && lanePositions[1].X < lanePositions[2].X && Math.Abs(lanePositions[0].Y - lanePositions[2].Y) < 1, "Lane gold, CS and XP must be directly comparable on one row.");
        var timeCharts = new[] { gold, lead, Chart("LaneHost"), Chart("CsLaneHost"), Chart("XpLaneHost") };
        Chart("XpLaneHost").InspectPoint(2); window.UpdateLayout();
        Check(timeCharts.All(c => c.SelectedIndex == 2) && Field<TextBlock>("FrameStatus").Text.Contains("10:01"), "A chart cursor must synchronize every timeline metric to the actual recorded frame.");
        Field<System.Windows.Controls.Slider>("Replay").Value = 605; window.UpdateLayout();
        Check(timeCharts.All(c => c.SelectedIndex == 2) && Field<TextBlock>("FrameStatus").Text.Contains("no interpolation"), "The common slider must select the preceding recorded frame across all charts.");
        Check(Field<TextBlock>("Early10").Text.Contains("500") && Field<TextBlock>("Early10").Text.Contains("XP"), "Early checkpoints must show all three comparisons together.");
        foreach (string field in new[] { "PlayerBars", "GoldBars", "VisionBars" })
        {
            var bars = Field<ItemsControl>(field); bars.BringIntoView(); window.UpdateLayout();
            Check(bars.Items.Count == 10, "Every metric panel must include both teams.");
            var tracks = VisualChildren(bars).OfType<System.Windows.Controls.ProgressBar>().ToArray();
            Check(tracks.Length == 10 && tracks.All(bar => bar.ActualWidth > 80 && bar.Value > 0 && bar.Maximum >= bar.Value), "Small comparison bars must have visible shared tracks at minimum width.");
        }
        Field<ItemsControl>("PlayerBars").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-players-preview.png");
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 1; window.UpdateLayout();
        Check(Field<TextBlock>("PlayerContext").Text.Contains("TOP"), "All graphs and tables must follow the chosen player/opponent context.");
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 0;
        Field<ComboBox>("EventKind").SelectedItem = "Combat"; Field<System.Windows.Controls.CheckBox>("OnlyPlayer").IsChecked = true;
        Check(Field<ListBox>("Events").Items.Count == 2, "Player combat filters must include deaths and assists.");
        Field<ComboBox>("EventWindow").SelectedIndex = 3;
        Check(Field<ListBox>("Events").Items.Count == 0, "Late-game filters cannot include early kills.");
        Field<ComboBox>("EventWindow").SelectedIndex = 0; Field<ComboBox>("EventKind").SelectedItem = "Items";
        Check(Field<ListBox>("Events").Items.Count == 3, "Purchases, sales and undo events must remain available on the flat page.");
        Field<ListBox>("Events").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-events-preview.png");
        Field<System.Windows.Controls.TextBox>("MatchSearch").Text = "Ahri";
        Check(matches.Items.Count == 10, "The game picker must search imported champions locally.");
        Field<System.Windows.Controls.TextBox>("MatchSearch").Text = ""; Field<ComboBox>("MatchOutcome").SelectedIndex = 1;
        Check(matches.Items.Count == 14, "Result filters must use the account's win/loss result.");
        Field<ComboBox>("MatchOutcome").SelectedIndex = 0; matches.SelectedIndex = 19;
        Check(Field<System.Windows.Controls.Button>("EnrichMatch").Visibility == Visibility.Visible && Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled, "Legacy data must retain explicit single-game enrichment.");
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
        Console.WriteLine("Flat analytics UI passed: six simultaneous linked trends, one navigation level, side-by-side economy and lane graphs, synchronized frame cursor, visible metric bars, compact game picker and local filters.");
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
                DeadSeconds = 43, CcSeconds = 20, Level = 16, Spell1 = 4, Spell2 = 14, Items = new() { 3020, 6655 }, Runes = new() { 8112 } }).ToList();
            match.Objectives.Add("Blue team: 3 dragons · 1 baron · 7 towers"); match.Objectives.Add("Red team: 1 dragon · 0 barons · 3 towers");
            history.Games[match.Id] = match;
            var timeline = new PerformanceTimeline { DetailVersion = i == 20 ? 0 : 2, Lane = new() { new() { Minute = 10, Seconds = 601, Gold = 500, Cs = 8, Xp = 200 }, new() { Minute = 15, Seconds = 900, Gold = 750, Cs = 12, Xp = 300 } },
                Events = new() { "10:03 Orianna · killed Syndra" }, Status = "Compared with the unique opponent on the same role." };
            if (i != 20)
            {
                for (int minute = 0; minute <= match.Seconds / 60; minute += 5)
                {
                    var frame = new ReviewFrame { Seconds = minute == 10 ? 601 : minute * 60, BlueGold = 5 * (1000 + minute * 400), RedGold = 5 * (1000 + minute * 350),
                        Players = Enumerable.Range(1, 10).Select(p => new ReviewPlayerFrame { Id = p, Gold = 1000 + minute * (p <= 5 ? 400 : 350), Cs = minute * (p <= 5 ? 8 : 7), Xp = minute * (p <= 5 ? 500 : 480), Level = Math.Min(18, 1 + minute / 2) }).ToList() };
                    timeline.Frames.Add(frame);
                }
                timeline.Plays.AddRange(new[] {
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
