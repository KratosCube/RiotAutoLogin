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
    private sealed record Choice(Account Account, string Label) { public override string ToString() => Label; }
    private sealed record Option(string Label, int Value) { public override string ToString() => Label; }
    private readonly Func<IReadOnlyList<Account>> _accounts;
    private readonly CancellationToken _lifetime;
    private readonly PerformanceStore _store = new(PerformanceStore.DefaultDirectory);
    private readonly PerformanceChart _trend = new(), _lane = new();
    private PerformanceHistory _history = new();
    private PerformanceMatch[] _filtered = Array.Empty<PerformanceMatch>();
    private PerformanceTimeline? _timeline;
    private CancellationTokenSource? _work;
    private bool _initializing = true, _loadFailed;
    private int _generation;

    internal PerformanceView(Func<IReadOnlyList<Account>> accounts, CancellationToken lifetime)
    {
        _accounts = accounts; _lifetime = lifetime; InitializeComponent();
        TrendHost.Content = _trend; LaneHost.Content = _lane;
        Queue.ItemsSource = new[] { new Option("All queues", 0), new Option("Solo / Duo", 420), new Option("Flex", 440), new Option("Ranked 5s", 710), new Option("ARAM", 450), new Option("Normal Draft", 400), new Option("Quickplay", 490) };
        Queue.DisplayMemberPath = "Label"; Queue.SelectedIndex = 0;
        Role.ItemsSource = new[] { "All roles", "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }; Role.SelectedIndex = 0;
        Period.ItemsSource = new[] { new Option("Last 7 days", 7), new Option("Last 30 days", 30), new Option("Last 90 days", 90), new Option("Last 365 days", 365) };
        Period.DisplayMemberPath = "Label"; Period.SelectedIndex = 1;
        Metric.ItemsSource = new[] { "CS/min", "DMG/min", "Vision/min", "Kill participation %", "KDA", "Win %" }; Metric.SelectedIndex = 0;
        LaneMetric.ItemsSource = new[] { "Gold difference", "CS difference", "XP difference" }; LaneMetric.SelectedIndex = 0;
        foreach (var grid in new[] { BlueTeam, RedTeam })
        {
            foreach (var column in new[] { ("Player", "Name", 145.0), ("Champion", "Champion", 110.0), ("Role", "Role", 95.0), ("K / D / A", "KdaLabel", 100.0), ("Damage", "Damage", 85.0), ("Gold", "Gold", 80.0), ("Vision", "Vision", 65.0) })
                grid.Columns.Add(new DataGridTextColumn { Header = column.Item1, Binding = new Binding(column.Item2), Width = column.Item3 });
            grid.SelectionChanged += Team_Changed;
        }
        _initializing = false;
        RefreshAccounts();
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
            Status.Text = history.Synced is { } time ? $"{history.Games.Count} games saved · synced {time.LocalDateTime:g}. Filters and charts use local data." : "No imported history. Sync latest 20 to begin; older games load in batches of 20.";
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
        string kp = current.Kp is { } value ? $"{value:F1}% KP" : "KP unavailable";
        Summary.Text = current.Games == 0 ? "No imported games match these filters" : $"{current.Games} games · last {filter.Days} days · imported sample";
        WinsValue.Text = current.Games > 0 ? $"{current.WinRate:F1}%" : "—";
        KdaValue.Text = current.Games > 0 ? $"{current.Kda:F2}" : "—";
        CsValue.Text = current.Games > 0 ? $"{current.Cs:F1}" : "—";
        DamageValue.Text = current.Games > 0 ? $"{current.Damage:F0}" : "—";
        KpValue.Text = current.Kp is { } participation ? $"{participation:F1}%" : "—";
        VisionValue.Text = current.Games > 0 ? $"{current.Vision:F2}" : "—";
        Comparison.Text = current.Games > 0 && previous.Games > 0 ? $"Previous {filter.Days} days ({previous.Games} imported games): {previous.WinRate:F1}% wins · {previous.Kda:F2} KDA · {previous.Cs:F1} CS/min · {previous.Damage:F0} DMG/min · {previous.Vision:F2} vision/min · KP {(previous.Kp is { } p ? p.ToString("F1") + "%" : "unavailable")}\nWin rate change: {current.WinRate - previous.WinRate:+0.0;-0.0;0.0} percentage points. Imported samples only." : $"Last {filter.Days} days · imported sample only. Previous equal period has {previous.Games} imported games; import older games to compare.";
        ChampionGrid.ItemsSource = PerformanceAnalysis.Champions(_filtered);
        string? selected = (Matches.SelectedItem as PerformanceMatch)?.Id;
        Matches.ItemsSource = _filtered.Reverse().ToArray();
        if (selected != null) Matches.SelectedItem = _filtered.FirstOrDefault(g => g.Id == selected);
        double MetricValue(PerformanceMatch g) => Metric.SelectedIndex switch { 1 => g.DamagePerMinute, 2 => g.VisionPerMinute, 3 => g.KillParticipation ?? double.NaN, 4 => (g.Own.Kills + g.Own.Assists) / (double)Math.Max(1, g.Own.Deaths), 5 => g.Own.Win ? 100 : 0, _ => g.CsPerMinute };
        var chartGames = _filtered.Where(g => double.IsFinite(MetricValue(g))).ToArray();
        _trend.Values = chartGames.Select(MetricValue).ToArray(); _trend.Average = PerformanceAnalysis.Rolling(_trend.Values);
        _trend.Unit = Metric.SelectedItem?.ToString() ?? "CS/min"; _trend.Labels = chartGames.Select(g => g.Label).ToArray(); _trend.InvalidateVisual();
        UpdateEarlyComparison();
    }
    private void Match_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Matches.SelectedItem is not PerformanceMatch match) { Detail.Visibility = Visibility.Collapsed; return; }
        Detail.Visibility = Visibility.Visible; DetailTitle.Text = match.Label;
        DetailStats.Text = $"Queue {match.Queue} · patch {match.Patch} · {match.Seconds / 60}:{match.Seconds % 60:00} · {match.DamagePerMinute:F0} DMG/min · {match.VisionPerMinute:F2} vision/min";
        BlueTeam.ItemsSource = match.Players.Where(p => p.Team == 100).ToArray(); RedTeam.ItemsSource = match.Players.Where(p => p.Team == 200).ToArray();
        Objectives.Text = string.Join("\n", match.Objectives); ShowBuild(match.Own);
        _timeline = _history.Timelines.GetValueOrDefault(match.Id);
        DisplayTimeline();
    }
    private void Team_Changed(object sender, SelectionChangedEventArgs e) { if (((DataGrid)sender).SelectedItem is PerformancePlayer player) ShowBuild(player); }
    private PerformancePlayer? _buildPlayer;
    private async void ShowBuild(PerformancePlayer player)
    {
        _buildPlayer = player;
        BuildDetails.Text = $"{player.Champion} · {player.Name}\nBuild: {player.BuildLabel}\nRunes: {player.RunesLabel}\nSelect a player in either team to inspect their build and runes.";
        if (Matches.SelectedItem is not PerformanceMatch match || Status.Text.StartsWith("UI fixture")) return;
        var names = await PerformanceAssets.NamesAsync(match.Patch);
        if (!ReferenceEquals(_buildPlayer, player) || _lifetime.IsCancellationRequested) return;
        string Names(IEnumerable<int> ids, string kind) => string.Join(" · ", ids.Select(id => names.TryGetValue(kind + id, out var name) ? $"{name} ({id})" : id.ToString()));
        BuildDetails.Text = $"{player.Champion} · {player.Name}\nBuild: {Names(player.Items, "item:")}\nRunes: {Names(player.Runes, "rune:")}\nSelect a player in either team to inspect their build and runes.";
    }
    private void DisplayTimeline()
    {
        EarlyStatus.Text = _timeline?.Status ?? "Timeline not downloaded. Open it once; subsequent visits use the saved copy.";
        Early10.Text = _timeline?.Checkpoint(10) ?? "@10: not loaded"; Early15.Text = _timeline?.Checkpoint(15) ?? "@15: not loaded";
        LoadTimeline.Content = _timeline == null ? "Load timeline and early game (1 API call)" : "Timeline saved locally";
        LoadTimeline.IsEnabled = _timeline == null && _work == null;
        Events.ItemsSource = _timeline?.Events;
        DrawLane(); UpdateEarlyComparison();
    }
    private void Lane_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing) DrawLane(); }
    private void DrawLane()
    {
        var frames = _timeline?.Lane ?? new List<LaneFrame>();
        _lane.Values = frames.Select(f => (double)(LaneMetric.SelectedIndex switch { 1 => f.Cs, 2 => f.Xp, _ => f.Gold })).ToArray();
        _lane.Average = Array.Empty<double>(); _lane.XValues = frames.Select(f => f.Seconds / 60.0).ToArray();
        _lane.Labels = frames.Select(f => $"Frame {f.Seconds / 60:00}:{f.Seconds % 60:00}").ToArray(); _lane.XLabel = "Minute of game"; _lane.Unit = LaneMetric.SelectedItem?.ToString() ?? "Gold difference"; _lane.InvalidateVisual();
    }
    private void UpdateEarlyComparison()
    {
        var histories = _filtered.Where(g => _history.Timelines.ContainsKey(g.Id)).Select(g => _history.Timelines[g.Id]).ToArray();
        string At(int minute)
        {
            var frames = histories.SelectMany(t => t.Lane).Where(f => f.Minute == minute).ToArray();
            return frames.Length == 0 ? $"@{minute}: no saved samples" : $"@{minute} ({frames.Length} games): {frames.Average(f => f.Gold):+0;-0;0} gold · {frames.Average(f => f.Cs):+0.0;-0.0;0.0} CS · {frames.Average(f => f.Xp):+0;-0;0} XP";
        }
        EarlyComparison.Text = "Your filtered games with saved timelines only\n" + At(10) + "\n" + At(15);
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
        _work = source; Accounts.IsEnabled = Sync.IsEnabled = Older.IsEnabled = LoadTimeline.IsEnabled = false; Cancel.Visibility = Visibility.Visible;
        foreach (var control in new System.Windows.Controls.Control[] { Queue, Role, Champion, Patch, Period, Metric, Matches }) control.IsEnabled = false;
        try
        {
            string key = await Task.Run(ApiKeyManager.GetApiKey, source.Token);
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Save a Riot API key in Settings first. Cached data remains available.");
            var service = new PerformanceService(RiotApiClient.Shared.GetAsync, _store);
            Status.Text = timeline ? "Loading timeline. Waiting for the shared API budget when necessary…" : "Syncing up to 20 games. Progress is saved after every match…";
            if (timeline) await service.TimelineAsync(choice.Account, _history, selectedMatch!, key, source.Token);
            else await service.SyncAsync(choice.Account, _history, key, older, message => Dispatcher.BeginInvoke(() => Status.Text = message), source.Token);
            Status.Text = $"{_history.Games.Count} games saved · {_history.Timelines.Count} timelines · graphs and filters make no API calls.";
        }
        catch (OperationCanceledException) { Status.Text = "Import paused. Saved games are retained; sync again to resume."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            _work = null;
            foreach (var control in new System.Windows.Controls.Control[] { Queue, Role, Champion, Patch, Period, Metric, Matches }) control.IsEnabled = true;
            Accounts.IsEnabled = Sync.IsEnabled = true; Older.IsEnabled = !_history.EndReached; Cancel.Visibility = Visibility.Collapsed;
            UpdateChoices(); Render();
            if (selectedMatch != null) Matches.SelectedItem = _filtered.FirstOrDefault(g => g.Id == selectedMatch.Id);
            if (Matches.SelectedItem is PerformanceMatch m) { _timeline = _history.Timelines.GetValueOrDefault(m.Id); DisplayTimeline(); }
        }
    }
    internal void ShowFixture(Account account, PerformanceHistory history)
    {
        ++_generation; _history = history; _initializing = true; Accounts.ItemsSource = new[] { new Choice(account, "Fixture#TEST · EUW") }; Accounts.SelectedIndex = 0;
        _initializing = false; UpdateChoices(); Render(); Status.Text = "UI fixture · no API calls";
    }
}
