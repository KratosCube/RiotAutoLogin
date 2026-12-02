using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView : System.Windows.Controls.UserControl
{
    private sealed record Choice(Account Account, string Label);
    private sealed record Option(string Label, int Value) { public override string ToString() => Label; }
    private readonly Func<IReadOnlyList<Account>> _accounts;
    private readonly CancellationToken _lifetime;
    private readonly PerformanceStore _store = new(PerformanceStore.DefaultDirectory);
    private readonly PerformanceChart[] _overviewCharts = Enumerable.Range(0, 6).Select(_ => new PerformanceChart { Height = 210 }).ToArray();
    private readonly PerformanceChart _lane = new() { Height = 250 }, _csLane = new() { Height = 250 }, _xpLane = new() { Height = 250 },
        _teamGold = new() { Height = 250 }, _teamLead = new() { Height = 250 },
        _level = new() { Height = 250, Stepped = true, TickValues = new double[] { 1, 3, 6, 9, 12, 15, 18 }, IncludeZero = false, FixedMinimum = 1, FixedMaximum = 18 }, _experience = new() { Height = 250 };
    private PerformanceChart[]? _timeCharts;
    private PerformanceChart[] TimeCharts => _timeCharts ??= new[] { _teamGold, _teamLead, _lane, _csLane, _xpLane, _level, _experience, _contextGold, _contextCs, _contextXp };
    private readonly RecommendationChart _intervals = new();
    private PerformanceHistory _history = new();
    private PerformanceMatch[] _filtered = Array.Empty<PerformanceMatch>(), _trendGames = Array.Empty<PerformanceMatch>();
    private PerformanceTimeline? _timeline;
    private CancellationTokenSource? _work;
    private bool _initializing = true, _loadFailed, _rendering, _fixture;
    private int _generation;
    private bool _reviewOpen;

    internal PerformanceView(Func<IReadOnlyList<Account>> accounts, CancellationToken lifetime)
    {
        _accounts = accounts; _lifetime = lifetime; InitializeComponent();
        _librarySearch.Tick += (_, _) => FlushLibrarySearch();
        Loaded += (_, _) => { if (_searchPending) FlushLibrarySearch(); };
        var hosts = new[] { TrendHost, DamageTrendHost, VisionTrendHost, KpTrendHost, KdaTrendHost, WinTrendHost };
        for (int i = 0; i < hosts.Length; i++) hosts[i].Content = _overviewCharts[i];
        LaneHost.Content = _lane; CsLaneHost.Content = _csLane; XpLaneHost.Content = _xpLane;
        LevelHost.Content = _level; ExperienceHost.Content = _experience;
        TeamGoldHost.Content = _teamGold; TeamLeadHost.Content = _teamLead; PickIntervalHost.Content = _intervals;
        Queue.ItemsSource = new[] { new Option("All queues", 0), new Option("Solo / Duo", 420), new Option("Flex", 440), new Option("Ranked 5s", 710), new Option("ARAM", 450), new Option("Normal Draft", 400), new Option("Quickplay", 490) };
        Queue.DisplayMemberPath = "Label"; Queue.SelectedIndex = 0;
        Role.ItemsSource = new[] { "All roles", "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }; Role.SelectedIndex = 0;
        Period.ItemsSource = new[] { new Option("Last 7 days", 7), new Option("Last 30 days", 30), new Option("Last 90 days", 90), new Option("Last 365 days", 365) };
        Period.DisplayMemberPath = "Label"; Period.SelectedIndex = 1;
        MatchOutcome.ItemsSource = new[] { "All results", "Wins", "Losses" }; MatchOutcome.SelectedIndex = 0;
        EventKind.ItemsSource = new[] { "All events", "Combat", "Objectives", "Items", "Vision", "Skills", "Key events" }; EventKind.SelectedItem = "Key events";
        EventWindow.ItemsSource = new[] { "Whole game", "Early · 0–15", "Mid · 15–25", "Late · 25+", "Cursor ±2 min" }; EventWindow.SelectedIndex = 0;
        PickQueue.ItemsSource = new[] { new Option("Solo / Duo", 420), new Option("Flex", 440), new Option("Normal Draft", 400), new Option("Quickplay", 490), new Option("Ranked 5s", 710) }; PickQueue.SelectedIndex = 0;
        PickRole.ItemsSource = new[] { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }; PickRole.SelectedIndex = 2;
        foreach (var grid in new[] { BlueTeam, RedTeam })
        {
            grid.Columns.Add(new DataGridTemplateColumn { Header = "Champion", SortMemberPath = "Champion", CellTemplate = (DataTemplate)FindResource("ChampionCell"), Width = 110 });
            foreach (var column in new[] { ("K / D / A", "KdaLabel", 75.0), ("CS", "Cs", 45.0), ("Damage", "Damage", 70.0), ("Gold", "Gold", 65.0), ("Vision", "Vision", 50.0) })
                grid.Columns.Add(new DataGridTextColumn { Header = column.Item1, Binding = new Binding(column.Item2), Width = column.Item3 });
            grid.SelectionChanged += Team_Changed;
        }
        foreach (var chart in _overviewCharts)
        {
            chart.PointSelected += index => { if (index >= 0 && index < _trendGames.Length) OpenMatch(_trendGames[index]); };
            chart.CursorChanged += index => { foreach (var other in _overviewCharts) if (!ReferenceEquals(other, chart)) other.SelectPoint(index, false); };
        }
        foreach (var chart in new[] { _lane, _csLane, _xpLane, _teamLead, _contextGold, _contextCs, _contextXp }) { chart.CenteredZero = true; chart.Kind = PerformanceChartKind.Lead; }
        _teamLead.PositiveName = "Blue ahead"; _teamLead.NegativeName = "Red ahead";
        foreach (var chart in TimeCharts)
        {
            chart.IntegerAxis = true;
            void Inspect(int index)
            {
                if (index >= 0 && index < chart.XValues.Length)
                {
                    double seconds = Math.Round(chart.XValues[index] * 60, 3);
                    if (Math.Abs(Replay.Value - seconds) < .001) RenderFrame(); else Replay.Value = seconds;
                }
                else RenderFrame();
            }
            chart.PointSelected += Inspect; chart.CursorChanged += Inspect;
        }
        _intervals.Selected += recommendation => { PickGrid.SelectedItem = recommendation; PickGrid.ScrollIntoView(recommendation); };
        SizeChanged += (_, _) => UpdateChartLayout();
        InitializeMomentContext(); InitializePurchaseTimeline();
        _initializing = false; RefreshAccounts();
        UpdateWorkspace();
        Unloaded += (_, _) => { _work?.Cancel(); _librarySearch.Stop(); };
    }

    private void UpdateChartLayout()
    {
        // Stable height bands avoid relaying out the entire review stack for every resize pixel.
        double chartHeight = ActualHeight >= 820 ? 270 : ActualHeight >= 700 ? 240 : 210;
        foreach (var chart in _overviewCharts) if (chart.Height != chartHeight) chart.Height = chartHeight;
        double reviewHeight = ActualWidth >= 1250 ? 310 : ActualWidth >= 1050 ? 280 : 250;
        foreach (var chart in TimeCharts) if (chart.Height != reviewHeight) chart.Height = reviewHeight;
        // Scoreboards contain six columns: stack them when each half would clip.
        TeamGrid.Columns = ActualWidth >= 850 ? 2 : 1;
        DetailedGrid.Columns = ActualWidth >= 850 ? 2 : 1;
    }

    internal void RefreshAccounts()
    {
        string? identity = Accounts.SelectedItem is Choice selected ? AnnualCsStore.Identity(selected.Account) : null;
        Accounts.ItemsSource = _accounts().Where(a => a.GameName.Length > 0 && a.TagLine.Length > 0)
            .GroupBy(AnnualCsStore.Identity).Select(g => g.First()).Select(a => new Choice(new Account { GameName = a.GameName, TagLine = a.TagLine, Region = a.Region },
                $"{a.GameName}#{a.TagLine} · {a.Region}")).ToArray();
        Accounts.SelectedItem = Accounts.Items.Cast<Choice>().FirstOrDefault(c => AnnualCsStore.Identity(c.Account) == identity) ?? Accounts.Items.Cast<Choice>().FirstOrDefault();
        if (Accounts.SelectedItem == null) { _history = new(); UpdateChoices(); Render(); Status.Text = "Add an account with its Riot ID in Accounts to import statistics."; Sync.IsEnabled = Older.IsEnabled = false; }
    }
    private async void Account_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || Accounts.SelectedItem is not Choice choice) return;
        _work?.Cancel(); int generation = ++_generation;
        Sync.IsEnabled = Older.IsEnabled = false; _loadFailed = false;
        _history = new(); UpdateChoices(); Render(); Status.Text = "Loading saved history…";
        try
        {
            var history = await Task.Run(() => _store.Load(AnnualCsStore.Identity(choice.Account)), _lifetime);
            if (generation != _generation || _lifetime.IsCancellationRequested) return;
            _history = history; UpdateChoices(); Render();
            Status.Text = history.Synced is { } time ? $"{history.Games.Count} games · synced {time.LocalDateTime:g} · local analysis" : "No imported history. Sync latest 20 to begin; older games load in batches of 20.";
            Sync.IsEnabled = true; Older.IsEnabled = !history.EndReached;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (generation == _generation) { _loadFailed = true; _history = new(); UpdateChoices(); Render(); Status.Text = $"History could not be loaded: {ex.Message} Original files retained in {PerformanceStore.DefaultDirectory}. Reopen this page after recovery."; } }
    }
    private void UpdateChoices()
    {
        _initializing = true;
        string champion = Champion.SelectedItem as string ?? "All champions", patch = Patch.SelectedItem as string ?? "All patches";
        Champion.ItemsSource = new[] { "All champions" }.Concat(_history.Games.Values.Select(g => g.Own.Champion).Distinct().OrderBy(x => x)).ToArray();
        Patch.ItemsSource = new[] { "All patches" }.Concat(_history.Games.Values.Select(g => g.Patch).Distinct().OrderByDescending(x => x)).ToArray();
        Champion.SelectedItem = Champion.Items.Contains(champion) ? champion : "All champions";
        Patch.SelectedItem = Patch.Items.Contains(patch) ? patch : "All patches";
        _initializing = false;
    }
    private PerformanceFilter Filter() => new((Queue.SelectedItem as Option)?.Value ?? 0, Role.SelectedIndex <= 0 ? "" : Role.SelectedItem?.ToString() ?? "",
        Champion.SelectedIndex <= 0 ? "" : Champion.SelectedItem?.ToString() ?? "", Patch.SelectedIndex <= 0 ? "" : Patch.SelectedItem?.ToString() ?? "", (Period.SelectedItem as Option)?.Value ?? 30);
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing) Render(); }
    private void Render()
    {
        if (_initializing) return;
        var filter = Filter(); var now = DateTimeOffset.UtcNow;
        _filtered = PerformanceAnalysis.Select(_history.Games.Values, filter, now);
        var current = PerformanceAnalysis.Totals(_filtered);
        var previous = PerformanceAnalysis.Totals(PerformanceAnalysis.Select(_history.Games.Values, filter, now, true));
        Summary.Text = current.Games == 0 ? "No imported games match these filters" : $"{current.Games} games · last {filter.Days} days · imported sample";
        WinsValue.Text = current.Games > 0 ? $"{current.WinRate:F1}%" : "—";
        KdaValue.Text = current.Games > 0 ? $"{current.Kda:F2}" : "—";
        CsValue.Text = current.Games > 0 ? $"{current.Cs:F1}" : "—";
        DamageValue.Text = current.Games > 0 ? $"{current.Damage:F0}" : "—";
        KpValue.Text = current.Kp is { } participation ? $"{participation:F1}%" : "—";
        VisionValue.Text = current.Games > 0 ? $"{current.Vision:F2}" : "—";
        Comparison.Text = current.Games > 0 && previous.Games > 0 ? $"Previous {filter.Days} days · {previous.Games} games: {previous.WinRate:F1}% wins · {previous.Kda:F2} KDA · {previous.Cs:F1} CS/min · {previous.Damage:F0} DMG/min · {previous.Vision:F2} vision/min. Win rate Δ {current.WinRate - previous.WinRate:+0.0;-0.0;0.0} pp." : $"Previous equal period: {previous.Games} imported games. Import older games to compare. All values describe your imported sample.";
        ChampionGrid.ItemsSource = PerformanceAnalysis.Champions(_filtered);
        _rendering = true; RecentMatches.ItemsSource = _filtered.Reverse().Take(6).ToArray(); _rendering = false;
        RenderLibrary();
        _trendGames = _filtered;
        string[] units = { "CS / min", "Damage / min", "Vision / min", "Kill participation %", "KDA", "Win rate & results" };
        var labels = _trendGames.Select(g => $"{g.Own.Champion} · {DateTimeOffset.FromUnixTimeSeconds(g.Started).LocalDateTime:dd MMM} · {g.ResultLabel}").ToArray();
        for (int metric = 0; metric < _overviewCharts.Length; metric++)
        {
            double Value(PerformanceMatch g) => metric switch { 1 => g.DamagePerMinute, 2 => g.VisionPerMinute, 3 => g.KillParticipation ?? double.NaN, 4 => (g.Own.Kills + g.Own.Assists) / (double)Math.Max(1, g.Own.Deaths), 5 => g.Own.Win ? 100 : 0, _ => g.CsPerMinute };
            var chart = _overviewCharts[metric];
            chart.Values = _trendGames.Select(Value).ToArray(); chart.Average = PerformanceAnalysis.Rolling(chart.Values);
            chart.Kind = metric == 5 ? PerformanceChartKind.Results : PerformanceChartKind.Points;
            chart.SeriesName = metric == 5 ? "Result" : "Game"; chart.AverageName = "Mean (5)";
            chart.FixedMinimum = metric is 3 or 5 ? 0 : null; chart.FixedMaximum = metric is 3 or 5 ? 100 : null;
            chart.Unit = units[metric]; chart.XLabel = "Game · oldest → newest";
            chart.Labels = labels;
            chart.SelectPoint(-1, false); chart.InvalidateVisual();
        }
        _picksDirty = true;
        if (Workspace.SelectedItem == PicksTab) RenderPicks(true);
    }
    private void Workspace_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || !ReferenceEquals(e.Source, Workspace)) return;
        UpdateWorkspace();
        if (Workspace.SelectedItem == PicksTab && _picksDirty) RenderPicks(true);

    }
    private void UpdateWorkspace()
    {
        bool detail = Workspace.SelectedItem == ReviewTab && _reviewOpen;
        var visibility = Workspace.SelectedItem == PicksTab || detail ? Visibility.Collapsed : Visibility.Visible;
        PatchFilter.Visibility = PeriodFilter.Visibility = detail ? Visibility.Collapsed : Visibility.Visible;
        QueueFilter.Visibility = RoleFilter.Visibility = ChampionFilter.Visibility = visibility;
    }
    private async void Sync_Click(object sender, RoutedEventArgs e) => await RunAsync(false, false);
    private async void Older_Click(object sender, RoutedEventArgs e) => await RunAsync(true, false);
    private async void Timeline_Click(object sender, RoutedEventArgs e) => await RunAsync(false, true);
    private void Cancel_Click(object sender, RoutedEventArgs e) => _work?.Cancel();
    private async Task RunAsync(bool older, bool timeline)
    {
        if (_work != null || _loadFailed || Accounts.SelectedItem is not Choice choice) return;
        var selectedMatch = Matches.SelectedItem as PerformanceMatch;
        if (timeline && selectedMatch == null) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        _work = source; Accounts.IsEnabled = Sync.IsEnabled = Older.IsEnabled = Workspace.IsEnabled = false; Cancel.Visibility = Visibility.Visible;
        foreach (var control in new System.Windows.Controls.Control[] { Queue, Role, Champion, Patch, Period }) control.IsEnabled = false;
        try
        {
            string key = await Task.Run(ApiKeyManager.GetApiKey, source.Token);
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Save a Riot API key in Settings first. Cached statistics remain available.");
            var service = new PerformanceService(RiotApiClient.Shared.GetAsync, _store);
            Status.Text = timeline ? "Completing this match analysis. Saved data is checked first…" : "Syncing up to 20 games. Each completed game is saved…";
            var history = _history;
            // Cache hits can complete synchronously. Keep parsing and checkpoint writes off the UI thread too.
            await Task.Run(async () =>
            {
                if (timeline) await service.CompleteAnalysisAsync(choice.Account, history, selectedMatch!, key, source.Token);
                else await service.SyncAsync(choice.Account, history, key, older, message => Dispatcher.BeginInvoke(() => Status.Text = message), source.Token);
            }, source.Token);
            Status.Text = $"{_history.Games.Count} games · {_history.Timelines.Count} timelines · analysis and recommendations use saved data";
        }
        catch (OperationCanceledException) { Status.Text = "Import paused. Saved games are retained; sync again to resume."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            _work = null;
            foreach (var control in new System.Windows.Controls.Control[] { Queue, Role, Champion, Patch, Period }) control.IsEnabled = true;
            Accounts.IsEnabled = Sync.IsEnabled = Workspace.IsEnabled = true; Older.IsEnabled = !_history.EndReached; Cancel.Visibility = Visibility.Collapsed;
            UpdateChoices(); Render();
            if (selectedMatch != null) Matches.SelectedItem = Matches.Items.Cast<PerformanceMatch>().FirstOrDefault(g => g.Id == selectedMatch.Id);
            if (Matches.SelectedItem is PerformanceMatch match) RenderMatch(match);
        }
    }
    internal void ShowFixture(Account account, PerformanceHistory history)
    {
        ++_generation; _fixture = true; _history = history; _initializing = true; Accounts.ItemsSource = new[] { new Choice(account, "Fixture#TEST · EUW") }; Accounts.SelectedIndex = 0;
        _initializing = false; UpdateChoices(); Render(); Status.Text = "UI fixture · no API calls";
    }
}
