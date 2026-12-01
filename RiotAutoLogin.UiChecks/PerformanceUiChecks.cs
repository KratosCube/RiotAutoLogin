using RiotAutoLogin;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using System.Windows;
using System.Windows.Controls;
using TabControl = System.Windows.Controls.TabControl;
using ListBox = System.Windows.Controls.ListBox;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;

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
        var account = new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" };
        var history = Fixture();
        view.ShowFixture(account, history); window.UpdateLayout();
        var summary = Field<TextBlock>("Summary"); var matches = Field<ListBox>("Matches");
        var metric = Field<ComboBox>("Metric"); var champions = Field<DataGrid>("ChampionGrid");
        var workspace = Field<TabControl>("Workspace");
        Check(summary.Text.Contains("20 games") && matches.Items.Count == 20 && champions.Items.Count == 2, "Analytics did not render the saved sample.");
        foreach (string field in new[] { "Accounts", "Queue", "Role", "Champion", "Patch", "Period", "Metric", "PickQueue", "PickRole", "PickEnemy" })
        {
            var combo = Field<ComboBox>(field); combo.ApplyTemplate();
            Check(combo.Template.FindName("FieldChrome", combo) is Border { Background: System.Windows.Media.SolidColorBrush brush } &&
                brush.Color == ((System.Windows.Media.SolidColorBrush)window.FindResource("SecondaryBackgroundBrush")).Color,
                "Analytics filter lost its dark readable surface: " + field);
            Check(!combo.IsVisible || combo.ActualHeight <= 40, "Analytics selected value must fit one line: " + field);
        }
        var queue = Field<ComboBox>("Queue"); queue.IsDropDownOpen = true; window.UpdateLayout();
        queue.SelectedIndex = 1; queue.IsDropDownOpen = false; window.UpdateLayout();
        Check(matches.Items.Count == 20, "Queue popup selection did not preserve the correct games.");
        queue.SelectedIndex = 0;
        metric.SelectedIndex = 1; window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-overview-preview.png");
        Field<System.Windows.Controls.Button>("ComparePeriods").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(Field<TextBlock>("Comparison").Visibility == Visibility.Visible, "Period comparison must remain directly available from the compact overview.");
        Field<System.Windows.Controls.Button>("ComparePeriods").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        window.UpdateLayout();
        var trend = (PerformanceChart)Field<ContentControl>("TrendHost").Content;
        var overview = Field<ScrollViewer>("OverviewScroll");
        var chartBounds = trend.TransformToAncestor(overview).TransformBounds(new Rect(trend.RenderSize));
        Check(chartBounds.Bottom <= overview.ActualHeight + 1, "The initial overview must keep the chart's bottom axis visible at minimum size.");
        Check(trend.Scale is { Minimum: 0 } && trend.PlotBounds.Width > 200 && trend.Scale.Ticks().Length >= 4, "Trend chart must have zero-based numeric ticks and a real plot area.");
        metric.SelectedIndex = 5; window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-winrate-preview.png");
        Check(trend.Scale?.Minimum == 0 && trend.Scale.Maximum == 100, "Win-rate graph must stay on a 0–100 percent scale.");
        void ChartKey(System.Windows.Input.Key key) => trend.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
            { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        ChartKey(System.Windows.Input.Key.Home); ChartKey(System.Windows.Input.Key.Right);
        Check(trend.SelectedIndex == 1, "Keyboard navigation must select the real adjacent chart observation.");
        ChartKey(System.Windows.Input.Key.Enter); window.UpdateLayout();
        Check(((PerformanceMatch)matches.SelectedItem).Id == "EUW1_19", "Enter must open the keyboard-selected game.");
        workspace.SelectedItem = view.FindName("OverviewTab"); window.UpdateLayout();
        trend.SelectPoint(2, true); window.UpdateLayout();
        Check(workspace.SelectedItem == view.FindName("ReviewTab") && ((PerformanceMatch)matches.SelectedItem).Id == "EUW1_18", "A chart point must open its actual chronological match.");
        matches.SelectedIndex = 0; window.UpdateLayout();
        Check(Field<DataGrid>("BlueTeam").Items.Count == 5 && Field<DataGrid>("RedTeam").Items.Count == 5 &&
            Field<TextBlock>("DetailStats").Text.Contains("65:00") && Field<TextBlock>("Early10").Text.Contains("500") && Field<TextBlock>("BuildDetails").Text.Contains("3020"),
            "Match detail, all teams, loadout or recorded early game did not render.");
        Check(!Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled, "Opening an enriched saved timeline must not offer another request.");
        Check(Field<ItemsControl>("PlayerBars").Items.Count == 10, "The metric visualization must include both teams on one shared scale.");
        Field<ComboBox>("TeamMetric").SelectedIndex = 2;
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 1; window.UpdateLayout();
        Check(Field<TextBlock>("PlayerContext").Text.Contains("TOP") && Field<DataGrid>("ReviewStats").Items.Count >= 15, "Selecting another player must update role comparison and detailed metrics.");
        Field<ComboBox>("ReviewPlayer").SelectedIndex = 0;
        AccountGridChecks.Capture(window, "performance-match-preview.png");
        var metricBars = VisualChildren(Field<ItemsControl>("PlayerBars")).OfType<System.Windows.Controls.ProgressBar>().ToArray();
        Check(metricBars.Length == 10 && metricBars.All(bar => bar.ActualWidth > 100 && bar.Value > 0 && bar.Maximum >= bar.Value),
            "Player comparison bars must have a visible shared track; a centered button presenter must not collapse their star columns.");
        var selectedRow = matches.ItemContainerGenerator.ContainerFromItem(matches.SelectedItem) as FrameworkElement;
        Check(selectedRow != null, "The current match row must be realized after rapid chart-to-library navigation.");
        var selectedBounds = selectedRow!.TransformToAncestor(matches).TransformBounds(new Rect(selectedRow.RenderSize));
        var visibleBounds = Rect.Intersect(selectedBounds, new Rect(matches.RenderSize));
        Check(!visibleBounds.IsEmpty && visibleBounds.Height >= Math.Min(selectedRow.ActualHeight, matches.ActualHeight) - 2,
            "A delayed scroll request for a previous game must not hide the selected match row.");
        var sections = Field<TabControl>("ReviewSections"); sections.SelectedItem = view.FindName("GoldTab");
        var replay = Field<System.Windows.Controls.Slider>("Replay"); replay.Value = 605; window.UpdateLayout();
        Check(Field<TextBlock>("FrameStatus").Text.Contains("10:01") && Field<TextBlock>("FrameStatus").Text.Contains("no interpolation"), "The frame explorer must show the real saved frame before the requested cursor.");
        Field<ScrollViewer>("ReviewScroll").ScrollToTop(); window.UpdateLayout();
        Field<ContentControl>("TeamGoldHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-economy-preview.png");
        var gold = (PerformanceChart)Field<ContentControl>("TeamGoldHost").Content;
        Check(gold.Values.Length > 10 && gold.Average.Length == gold.Values.Length && gold.Values[2] - gold.Average[2] == 2500 && gold.Markers.Length > 0,
            "Team economy must show both full teams and objective markers using actual frames.");
        Field<ComboBox>("LaneMetric").SelectedIndex = 2;
        Field<ScrollViewer>("ReviewScroll").ScrollToEnd(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-lane-preview.png");
        sections.SelectedItem = view.FindName("EventsTab"); Field<ScrollViewer>("ReviewScroll").ScrollToTop();
        Field<ComboBox>("EventKind").SelectedItem = "Combat"; Field<System.Windows.Controls.CheckBox>("OnlyPlayer").IsChecked = true; window.UpdateLayout();
        Check(Field<ListBox>("Events").Items.Count == 2 && Field<TextBlock>("EventSummary").Text.Contains("kills, deaths and assists"), "Combat filters must retain selected-player deaths and assists.");
        Field<ComboBox>("EventWindow").SelectedIndex = 3; window.UpdateLayout();
        Check(Field<ListBox>("Events").Items.Count == 0, "A late-game event window cannot include early kills.");
        Field<ComboBox>("EventWindow").SelectedIndex = 0; Field<ComboBox>("EventKind").SelectedItem = "Items"; window.UpdateLayout();
        Check(Field<ListBox>("Events").Items.Count == 3, "The selected player's purchases, sale and undo must be visible.");
        AccountGridChecks.Capture(window, "performance-events-preview.png");
        sections.SelectedItem = view.FindName("ScoreboardTab");
        Field<System.Windows.Controls.TextBox>("MatchSearch").Text = "Ahri"; window.UpdateLayout();
        Check(matches.Items.Count == 10, "The match library must search the saved champions locally.");
        Field<System.Windows.Controls.TextBox>("MatchSearch").Text = "";
        Field<ComboBox>("MatchOutcome").SelectedIndex = 1; window.UpdateLayout();
        Check(matches.Items.Count == 14, "Win/loss library filters must use the account's result.");
        Field<ComboBox>("MatchOutcome").SelectedIndex = 0;
        matches.SelectedIndex = 19; window.UpdateLayout();
        Check(Field<System.Windows.Controls.Button>("EnrichMatch").Visibility == Visibility.Visible && Field<System.Windows.Controls.Button>("LoadTimeline").IsEnabled && Field<TextBlock>("EarlyStatus").Text.Contains("Legacy"),
            "Legacy games must retain saved data and offer explicit, selected-game enrichment.");
        workspace.SelectedItem = view.FindName("PicksTab"); window.UpdateLayout();
        var picks = Field<DataGrid>("PickGrid");
        Check(picks.Items.Count == 2 && Field<TextBlock>("PickSummary").Text.Contains("20 eligible"), "Personal recommendations must use the chosen role and queue.");
        Check(((PickRecommendation)picks.Items[0]).Supported && Field<TextBlock>("PickEvidence").Text.Contains("Wilson"), "The advisor must expose sample support and uncertainty.");
        Field<ComboBox>("PickEnemy").SelectedItem = "Zed"; window.UpdateLayout();
        Check(picks.Items.Cast<PickRecommendation>().Any(p => p.MatchupGames == 0) && picks.Items.Cast<PickRecommendation>().Any(p => p.MatchupGames == 10), "Matchup evidence cannot be invented for champions with no saved matchup.");
        Field<ScrollViewer>("PicksScroll").ScrollToTop(); window.UpdateLayout();
        Field<ContentControl>("PickIntervalHost").BringIntoView(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-picks-preview.png");
        Field<ScrollViewer>("PicksScroll").ScrollToEnd(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-pick-evidence-preview.png");
        Field<ComboBox>("PickRole").SelectedItem = "TOP"; window.UpdateLayout();
        Check(picks.Items.Count == 0 && Field<TextBlock>("PickSummary").Text.Contains("No eligible"), "The advisor must not fill a missing role using another role's results.");
        Field<ComboBox>("PickRole").SelectedItem = "MIDDLE";
        Field<ComboBox>("Champion").SelectedItem = "Ahri"; window.UpdateLayout();
        Check(champions.Items.Count == 1 && picks.Items.Count == 2, "Overview champion filtering must not silently restrict the pick shortlist.");
        Field<ComboBox>("Champion").SelectedIndex = 0;
        queue.SelectedIndex = 2; window.UpdateLayout();
        Check(matches.Items.Count == 0 && summary.Text.Contains("No imported"), "Changing filters did not produce the correct empty library.");
        queue.SelectedIndex = 0;
        foreach (string name in new[] { "OverviewScroll", "ReviewScroll", "PicksScroll" })
            Check(Field<ScrollViewer>(name).ScrollableWidth <= 1, "Analytics must not clip horizontally at minimum size: " + name);
        Check(view.ActualWidth <= window.ActualWidth, "Analytics must fit inside the minimum window.");
        Console.WriteLine("Analytics Studio UI passed: local library search, chart-to-match navigation, axes, player comparisons, real-frame scrubber, event filters, legacy enrichment actions, personal pick evidence and minimum layout.");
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
