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
    private readonly PerformanceChart _trend = new(), _lane = new(), _teamGold = new();
    private readonly RecommendationChart _intervals = new();
    private PerformanceHistory _history = new();
    private PerformanceMatch[] _filtered = Array.Empty<PerformanceMatch>(), _trendGames = Array.Empty<PerformanceMatch>();
    private PerformanceTimeline? _timeline;
    private CancellationTokenSource? _work;
    private bool _initializing = true, _loadFailed, _rendering, _fixture;
    private int _generation;

    internal PerformanceView(Func<IReadOnlyList<Account>> accounts, CancellationToken lifetime)
    {
        _accounts = accounts; _lifetime = lifetime; InitializeComponent();
        TrendHost.Content = _trend; LaneHost.Content = _lane; TeamGoldHost.Content = _teamGold; PickIntervalHost.Content = _intervals;
        Queue.ItemsSource = new[] { new Option("All queues", 0), new Option("Solo / Duo", 420), new Option("Flex", 440), new Option("Ranked 5s", 710), new Option("ARAM", 450), new Option("Normal Draft", 400), new Option("Quickplay", 490) };
        Queue.DisplayMemberPath = "Label"; Queue.SelectedIndex = 0;
        Role.ItemsSource = new[] { "All roles", "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }; Role.SelectedIndex = 0;
        Period.ItemsSource = new[] { new Option("Last 7 days", 7), new Option("Last 30 days", 30), new Option("Last 90 days", 90), new Option("Last 365 days", 365) };
        Period.DisplayMemberPath = "Label"; Period.SelectedIndex = 1;
        Metric.ItemsSource = new[] { "CS/min", "DMG/min", "Vision/min", "Kill participation %", "KDA", "Win %" }; Metric.SelectedIndex = 0;
        LaneMetric.ItemsSource = new[] { "Gold difference", "CS difference", "XP difference" }; LaneMetric.SelectedIndex = 0;
        TeamMetric.ItemsSource = new[] { "Champion damage", "Gold earned", "Total CS", "Vision score" }; TeamMetric.SelectedIndex = 0;
        MatchOutcome.ItemsSource = new[] { "All results", "Wins", "Losses" }; MatchOutcome.SelectedIndex = 0;
        EventKind.ItemsSource = new[] { "All events", "Combat", "Objectives", "Items", "Vision", "Skills" }; EventKind.SelectedIndex = 0;
        EventWindow.ItemsSource = new[] { "Whole game", "Early · 0–15", "Mid · 15–25", "Late · 25+", "Cursor ±2 min" }; EventWindow.SelectedIndex = 0;
        PickQueue.ItemsSource = new[] { new Option("Solo / Duo", 420), new Option("Flex", 440), new Option("Normal Draft", 400), new Option("Quickplay", 490), new Option("Ranked 5s", 710) }; PickQueue.SelectedIndex = 0;
        PickRole.ItemsSource = new[] { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }; PickRole.SelectedIndex = 2;
        foreach (var grid in new[] { BlueTeam, RedTeam })
        {
            foreach (var column in new[] { ("Player", "Name", 130.0), ("Champion", "Champion", 95.0), ("Role", "Role", 85.0), ("K / D / A", "KdaLabel", 92.0), ("CS", "Cs", 60.0), ("Damage", "Damage", 80.0), ("Gold", "Gold", 75.0), ("Vision", "Vision", 60.0) })
                grid.Columns.Add(new DataGridTextColumn { Header = column.Item1, Binding = new Binding(column.Item2), Width = column.Item3 });
            grid.SelectionChanged += Team_Changed;
        }
        _trend.PointSelected += index => { if (index >= 0 && index < _trendGames.Length) OpenMatch(_trendGames[index]); };
        _teamGold.PointSelected += index => { if (_timeline != null && index < _timeline.Frames.Count) Replay.Value = _timeline.Frames[index].Seconds; };
        _lane.PointSelected += index => { if (index < _lane.XValues.Length) Replay.Value = _lane.XValues[index] * 60; };
        _intervals.Selected += recommendation => { PickGrid.SelectedItem = recommendation; PickGrid.ScrollIntoView(recommendation); };
        _initializing = false; RefreshAccounts();
        LayoutUpdated += (_, _) => FitOverviewChart();
        Unloaded += (_, _) => _work?.Cancel();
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
        double Value(PerformanceMatch g) => Metric.SelectedIndex switch { 1 => g.DamagePerMinute, 2 => g.VisionPerMinute, 3 => g.KillParticipation ?? double.NaN, 4 => (g.Own.Kills + g.Own.Assists) / (double)Math.Max(1, g.Own.Deaths), 5 => g.Own.Win ? 100 : 0, _ => g.CsPerMinute };
        _trendGames = _filtered;
        _trend.Values = _trendGames.Select(Value).ToArray(); _trend.Average = PerformanceAnalysis.Rolling(_trend.Values);
        _trend.SeriesName = Metric.SelectedIndex == 5 ? "Game result (win 100 / loss 0)" : "Per-game";
        _trend.AverageName = Metric.SelectedIndex == 5 ? "5-game win rate" : "5-game mean";
        _trend.FixedMinimum = Metric.SelectedIndex is 3 or 5 ? 0 : null; _trend.FixedMaximum = Metric.SelectedIndex is 3 or 5 ? 100 : null;
        _trend.Unit = Metric.SelectedItem?.ToString() ?? "CS/min"; _trend.Labels = _trendGames.Select(g => g.Label).ToArray(); _trend.SelectPoint(-1, false); _trend.InvalidateVisual();
        UpdateEarlyComparison(); RenderPicks(true);
    }
    private void ComparePeriods_Click(object sender, RoutedEventArgs e)
    {
        Comparison.Visibility = Comparison.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        ComparePeriods.Content = Comparison.Visibility == Visibility.Visible ? "Hide comparison" : "Compare periods";
    }
    private void FitOverviewChart()
    {
        if (_initializing || !OverviewScroll.IsVisible || OverviewScroll.ViewportHeight < 100 || TrendHeading.ActualHeight <= 0) return;
        double available = OverviewScroll.ViewportHeight - OverviewTotals.ActualHeight - OverviewTotals.Margin.Bottom -
            TrendHeading.ActualHeight - TrendCard.Padding.Top - TrendCard.Padding.Bottom - 4;
        double height = Math.Clamp(available, 205, 340);
        if (Math.Abs(_trend.Height - height) > 1) _trend.Height = height;
    }
    private async void Sync_Click(object sender, RoutedEventArgs e) => await RunAsync(false, false);
    private async void Older_Click(object sender, RoutedEventArgs e) => await RunAsync(true, false);
    private async void Timeline_Click(object sender, RoutedEventArgs e) => await RunAsync(false, true);
    private async void Enrich_Click(object sender, RoutedEventArgs e) => await RunAsync(false, false, true);
    private void Cancel_Click(object sender, RoutedEventArgs e) => _work?.Cancel();
    private async Task RunAsync(bool older, bool timeline, bool enrich = false)
    {
        if (_work != null || _loadFailed || Accounts.SelectedItem is not Choice choice) return;
        var selectedMatch = Matches.SelectedItem as PerformanceMatch;
        if ((timeline || enrich) && selectedMatch == null) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        _work = source; Accounts.IsEnabled = Sync.IsEnabled = Older.IsEnabled = Workspace.IsEnabled = false; Cancel.Visibility = Visibility.Visible;
        foreach (var control in new System.Windows.Controls.Control[] { Queue, Role, Champion, Patch, Period }) control.IsEnabled = false;
        try
        {
            string key = await Task.Run(ApiKeyManager.GetApiKey, source.Token);
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Save a Riot API key in Settings first. Cached statistics remain available.");
            var service = new PerformanceService(RiotApiClient.Shared.GetAsync, _store);
            Status.Text = timeline || enrich ? "Reading cached detail first; an uncached request uses the shared API budget…" : "Syncing up to 20 games. Each completed game is saved…";
            if (timeline) await service.TimelineAsync(choice.Account, _history, selectedMatch!, key, source.Token);
            else if (enrich) await service.EnrichMatchAsync(choice.Account, _history, selectedMatch!, key, source.Token);
            else await service.SyncAsync(choice.Account, _history, key, older, message => Dispatcher.BeginInvoke(() => Status.Text = message), source.Token);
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
