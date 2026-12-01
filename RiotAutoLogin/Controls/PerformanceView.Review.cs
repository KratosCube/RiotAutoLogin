using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private sealed record PlayerChoice(PerformancePlayer? Player, string Label);
    private sealed record BarRow(PerformancePlayer Player, string Label, string FullLabel, double Value, double Maximum, string Color);
    private sealed record EventRow(string Clock, string Title, string Detail);
    private bool _changingPlayer;
    private Dictionary<string, string> _catalog = new();
    private PerformancePlayer? _buildPlayer;
    private string _catalogMatch = "";
    private int _revealRequest;
    private PerformancePlayer? Inspected => (ReviewPlayer.SelectedItem as PlayerChoice)?.Player;
    private PerformancePlayer? Opponent => (ReviewOpponent.SelectedItem as PlayerChoice)?.Player;

    private void Library_Changed(object sender, TextChangedEventArgs e) { if (!_initializing && !_rendering) RenderLibrary(); }
    private void Outcome_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing && !_rendering) RenderLibrary(); }
    private void RenderLibrary()
    {
        string? selected = (Matches.SelectedItem as PerformanceMatch)?.Id;
        string search = MatchSearch.Text.Trim();
        var library = _filtered.Where(g => (MatchOutcome.SelectedIndex != 1 || g.Own.Win) && (MatchOutcome.SelectedIndex != 2 || !g.Own.Win) &&
            (search.Length == 0 || g.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            g.Players.Any(p => p.Champion.Contains(search, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))))
            .Reverse().ToArray();
        _rendering = true; Matches.ItemsSource = library; Matches.SelectedItem = library.FirstOrDefault(g => g.Id == selected); _rendering = false;
        if (Matches.SelectedItem is PerformanceMatch match) RenderMatch(match);
        else { Detail.Visibility = Visibility.Collapsed; ReviewEmpty.Visibility = Visibility.Visible; _timeline = null; _buildPlayer = null; }
    }
    private void Recent_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing && !_rendering && RecentMatches.SelectedItem is PerformanceMatch match) OpenMatch(match); }
    private void OpenMatch(PerformanceMatch match)
    {
        MatchSearch.Text = ""; MatchOutcome.SelectedIndex = 0;
        Workspace.SelectedItem = ReviewTab;
        Matches.SelectedItem = Matches.Items.Cast<PerformanceMatch>().FirstOrDefault(g => g.Id == match.Id);
        if (Matches.SelectedItem is PerformanceMatch selected) RevealMatch(selected);
    }
    private void RevealMatch(PerformanceMatch match)
    {
        int request = ++_revealRequest;
        // Virtualized rows may not exist until Loaded. Discard older requests
        // so a delayed chart navigation cannot scroll away from a newer choice.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (_lifetime.IsCancellationRequested || request != _revealRequest ||
                (Matches.SelectedItem as PerformanceMatch)?.Id != match.Id) return;
            Matches.UpdateLayout(); Matches.ScrollIntoView(Matches.SelectedItem);
        }));
    }
    private void Newer_Click(object sender, RoutedEventArgs e) { if (Matches.SelectedIndex > 0) Matches.SelectedIndex--; }
    private void OlderMatch_Click(object sender, RoutedEventArgs e) { if (Matches.SelectedIndex < Matches.Items.Count - 1) Matches.SelectedIndex++; }
    private void Match_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _rendering) return;
        if (Matches.SelectedItem is PerformanceMatch match) { RenderMatch(match); ReviewScroll.ScrollToTop(); }
        else { Detail.Visibility = Visibility.Collapsed; ReviewEmpty.Visibility = Visibility.Visible; _timeline = null; _buildPlayer = null; }
    }
    private void RenderMatch(PerformanceMatch match)
    {
        RevealMatch(match);
        Detail.Visibility = Visibility.Visible; ReviewEmpty.Visibility = Visibility.Collapsed;
        DetailTitle.Text = match.Own.Champion + " · " + match.Own.Role;
        MatchResult.Text = (match.Own.Win ? "VICTORY" : "DEFEAT") + " · " + DateTimeOffset.FromUnixTimeSeconds(match.Started).LocalDateTime.ToString("g");
        MatchResult.Foreground = new SolidColorBrush(match.Own.Win ? Color.FromRgb(90, 193, 244) : Color.FromRgb(242, 165, 133));
        DetailStats.Text = $"{match.Own.KdaLabel} · {match.Seconds / 60}:{match.Seconds % 60:00} · queue {match.Queue} · patch {match.Patch}";
        DetailStats.ToolTip = $"{match.Id}\n{match.CsPerMinute:F1} CS/min · {match.DamagePerMinute:F0} DMG/min · {match.VisionPerMinute:F2} vision/min";
        _changingPlayer = true;
        int playerId = _catalogMatch == match.Id ? Inspected?.Id ?? match.OwnId : match.OwnId;
        ReviewPlayer.ItemsSource = match.Players.Select(p => new PlayerChoice(p, $"{p.Champion} · {p.Role}" )).ToArray();
        ReviewPlayer.SelectedItem = ReviewPlayer.Items.Cast<PlayerChoice>().FirstOrDefault(p => p.Player?.Id == playerId) ?? ReviewPlayer.Items.Cast<PlayerChoice>().First();
        BlueTeam.ItemsSource = match.Players.Where(p => p.Team == 100).ToArray(); RedTeam.ItemsSource = match.Players.Where(p => p.Team == 200).ToArray();
        _changingPlayer = false;
        if (_catalogMatch != match.Id) { _catalog = new(); _catalogMatch = match.Id; Replay.Value = 0; }
        Objectives.Text = string.Join("\n", match.Objectives);
        EnrichMatch.Visibility = match.DetailVersion >= 2 ? Visibility.Collapsed : Visibility.Visible;
        NewerMatch.IsEnabled = Matches.SelectedIndex > 0; OlderMatch.IsEnabled = Matches.SelectedIndex < Matches.Items.Count - 1;
        _timeline = _history.Timelines.GetValueOrDefault(match.Id);
        ReviewNotes.ItemsSource = MatchReview.Insights(match, _filtered);
        UpdateOpponent(); DisplayTimeline(); RenderPlayers();
    }
    private void ReviewPlayer_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _changingPlayer) return;
        UpdateOpponent(); RenderPlayers(); DrawLane(); RenderEvents(); RenderFrame();
    }
    private void UpdateOpponent()
    {
        if (Matches.SelectedItem is not PerformanceMatch match || Inspected is not { } player) return;
        _changingPlayer = true;
        var choices = new[] { new PlayerChoice(null, "No role opponent") }.Concat(match.Players.Where(p => p.Team != player.Team).Select(p => new PlayerChoice(p, $"{p.Champion} · {p.Role}"))).ToArray();
        ReviewOpponent.ItemsSource = choices;
        int? opponent = MatchReview.RoleOpponent(match, player)?.Id;
        ReviewOpponent.SelectedItem = choices.FirstOrDefault(c => c.Player?.Id == opponent) ?? choices[0];
        _changingPlayer = false;
    }
    private void ReviewOpponent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _changingPlayer) return;
        RenderPlayers(); DrawLane(); RenderFrame();
    }
    private void Team_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_changingPlayer || ((DataGrid)sender).SelectedItem is not PerformancePlayer player) return;
        ReviewPlayer.SelectedItem = ReviewPlayer.Items.Cast<PlayerChoice>().FirstOrDefault(c => c.Player?.Id == player.Id);
    }
    private void PlayerBar_Click(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.Button)sender).Tag is PerformancePlayer player)
            ReviewPlayer.SelectedItem = ReviewPlayer.Items.Cast<PlayerChoice>().FirstOrDefault(c => c.Player?.Id == player.Id);
    }
    private void TeamMetric_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing) RenderBars(); }
    private void RenderBars()
    {
        if (Matches.SelectedItem is not PerformanceMatch match) return;
        double Value(PerformancePlayer p) => TeamMetric.SelectedIndex switch { 1 => p.Gold, 2 => p.Cs, 3 => p.Vision, _ => p.Damage };
        double max = Math.Max(1, match.Players.Max(Value));
        PlayerBars.ItemsSource = match.Players.OrderBy(p => p.Team).ThenByDescending(Value).Select(p => new BarRow(p,
            (p.Id == match.OwnId ? "You · " : "") + p.Champion, p.Name + " · " + p.Role, Value(p), max, p.Team == 100 ? "#5AC1F4" : "#F2A585")).ToArray();
    }
    private void RenderPlayers()
    {
        if (Matches.SelectedItem is not PerformanceMatch match || Inspected is not { } player) return;
        PlayerContext.Text = $"{player.Name} · {player.Champion} · {player.KdaLabel}" + (Opponent is { } enemy ? $" · vs {enemy.Champion} ({enemy.Role})" : "\nNo unique role opponent. Choose an enemy explicitly to compare.");
        ReviewStats.ItemsSource = MatchReview.Stats(match, player, Opponent);
        RenderBars(); ShowBuild(match, player);
    }
    private async void ShowBuild(PerformanceMatch match, PerformancePlayer player)
    {
        _buildPlayer = player; WriteBuild(player);
        if (_fixture) return;
        var names = await PerformanceAssets.NamesAsync(match.Patch);
        if (!ReferenceEquals(_buildPlayer, player) || _lifetime.IsCancellationRequested || (Matches.SelectedItem as PerformanceMatch)?.Id != match.Id) return;
        _catalog = names; WriteBuild(player); RenderEvents();
    }
    private string CatalogName(int id, string kind) => id == 0 ? "none" : _catalog.TryGetValue(kind + id, out var name) ? $"{name} ({id})" : id.ToString();
    private void WriteBuild(PerformancePlayer player)
    {
        string Names(IEnumerable<int> ids, string kind) => string.Join(" · ", ids.Select(id => CatalogName(id, kind)));
        BuildDetails.Text = $"{player.Champion} · {player.Name}\nFinal build: {(player.Items.Count == 0 ? "No items" : Names(player.Items, "item:"))}\nRunes: {(player.Runes.Count == 0 ? "Unavailable" : Names(player.Runes, "rune:"))}";
        if (player.Spell1.HasValue || player.Spell2.HasValue)
            BuildDetails.Text += $"\nSummoner spells: {(player.Spell1.HasValue ? CatalogName(player.Spell1.Value, "spell:") : "—")} · {(player.Spell2.HasValue ? CatalogName(player.Spell2.Value, "spell:") : "—")}";
        BuildDetails.Text += "\nThe event explorer lists actual purchases, sales, undos and skill level-ups when the enriched timeline is saved.";
    }
    private void DisplayTimeline()
    {
        bool enriched = _timeline?.DetailVersion >= 2;
        EarlyStatus.Text = _timeline == null ? "Timeline not downloaded. Open once; later visits use the saved copy." : !enriched ? "Legacy timeline saved. Enrich it once to unlock team gold, the frame explorer and event filters; raw cache is checked first." : _timeline.Status;
        LoadTimeline.Content = _timeline == null ? "Load timeline · at most 1 API call" : !enriched ? "Enrich timeline · cache first" : "Timeline saved locally";
        LoadTimeline.IsEnabled = !enriched && _work == null;
        LoadTimeline.Visibility = enriched ? Visibility.Collapsed : Visibility.Visible;
        DetailActions.Visibility = enriched && EnrichMatch.Visibility == Visibility.Collapsed ? Visibility.Collapsed : Visibility.Visible;
        Replay.IsEnabled = _timeline?.Frames.Count > 0;
        Replay.Maximum = (Matches.SelectedItem as PerformanceMatch)?.Seconds ?? 1; Replay.SmallChange = 60; Replay.LargeChange = 300;
        var frames = _timeline?.Frames ?? new();
        _teamGold.Values = frames.Select(f => f.BlueGold.HasValue ? (double)f.BlueGold.Value : double.NaN).ToArray();
        _teamGold.Average = frames.Select(f => f.RedGold.HasValue ? (double)f.RedGold.Value : double.NaN).ToArray();
        _teamGold.XValues = frames.Select(f => f.Seconds / 60.0).ToArray(); _teamGold.Labels = frames.Select(f => "Recorded frame " + Clock(f.Seconds)).ToArray();
        _teamGold.SeriesName = "Blue team"; _teamGold.AverageName = "Red team"; _teamGold.Unit = "Total earned gold"; _teamGold.XLabel = "Game time (minutes)";
        _teamGold.Markers = (_timeline?.Plays ?? new()).Where(p => p.Category == "Objectives").Select(p => new ChartMarker(p.Seconds / 60.0, Clock(p.Seconds) + " " + p.Detail)).ToArray();
        _teamGold.InvalidateVisual();
        DrawLane(); UpdateEarlyComparison(); RenderEvents(); RenderFrame();
    }
    private static string Clock(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";
    private void Lane_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing) DrawLane(); }
    private (int Seconds, double Value)[] LaneValues()
    {
        if (_timeline == null || Inspected is not { } player || Opponent is not { } opponent) return Array.Empty<(int, double)>();
        if (_timeline.DetailVersion < 2)
        {
            if (Matches.SelectedItem is not PerformanceMatch match || player.Id != match.OwnId || MatchReview.RoleOpponent(match, player)?.Id != opponent.Id) return Array.Empty<(int, double)>();
            return _timeline.Lane.Select(f => (f.Seconds, (double)(LaneMetric.SelectedIndex switch { 1 => f.Cs, 2 => f.Xp, _ => f.Gold }))).ToArray();
        }
        int? Value(ReviewPlayerFrame? f) => LaneMetric.SelectedIndex switch { 1 => f?.Cs, 2 => f?.Xp, _ => f?.Gold };
        return _timeline.Frames.Select(f =>
        {
            int? own = Value(f.Players.FirstOrDefault(p => p.Id == player.Id)), enemy = Value(f.Players.FirstOrDefault(p => p.Id == opponent.Id));
            return (f.Seconds, own.HasValue && enemy.HasValue ? (double)(own.Value - enemy.Value) : double.NaN);
        }).ToArray();
    }
    private void DrawLane()
    {
        var values = LaneValues();
        _lane.Values = values.Select(f => f.Value).ToArray(); _lane.Average = Array.Empty<double>(); _lane.XValues = values.Select(f => f.Seconds / 60.0).ToArray();
        _lane.SeriesName = "Player − opponent"; _lane.Labels = values.Select(f => "Recorded frame " + Clock(f.Seconds)).ToArray(); _lane.XLabel = "Game time (minutes)"; _lane.Unit = LaneMetric.SelectedItem?.ToString() ?? "Gold difference"; _lane.InvalidateVisual();
        string At(int minute)
        {
            var sample = values.FirstOrDefault(f => f.Seconds / 60 == minute && f.Seconds % 60 <= 15 && double.IsFinite(f.Value));
            return sample.Seconds == 0 ? $"@{minute}: unavailable for this comparison" : $"@{minute} · frame {Clock(sample.Seconds)} · {sample.Value:+0;-0;0} {_lane.Unit}";
        }
        Early10.Text = At(10); Early15.Text = At(15);
    }
    private void Replay_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_initializing) { RenderFrame(); if (EventWindow.SelectedIndex == 4) RenderEvents(); } }
    private void RenderFrame()
    {
        var frames = _timeline?.Frames ?? new();
        var frame = frames.LastOrDefault(f => f.Seconds <= Replay.Value);
        if (frame == null) { FrameStatus.Text = "No recorded frame before this cursor. Load an enriched timeline to explore the game."; return; }
        string Stats(PerformancePlayer? player)
        {
            var f = frame.Players.FirstOrDefault(p => p.Id == player?.Id);
            string Number(int? value) => value.HasValue ? value.Value.ToString("N0") : "—";
            return player == null ? "No opponent selected" : $"{player.Champion}: {Number(f?.Gold)} gold · {Number(f?.Cs)} CS · {Number(f?.Xp)} XP · level {Number(f?.Level)}";
        }
        FrameStatus.Text = $"Cursor {Clock((int)Replay.Value)} → recorded {Clock(frame.Seconds)} (no interpolation)\n{Stats(Inspected)}\n{Stats(Opponent)}";
        int index = frames.IndexOf(frame); _teamGold.SelectPoint(index, false);
        var lane = LaneValues(); _lane.SelectPoint(Array.FindLastIndex(lane, f => f.Seconds <= Replay.Value), false);
    }
    private void UpdateEarlyComparison()
    {
        var histories = _filtered.Where(g => _history.Timelines.ContainsKey(g.Id)).Select(g => _history.Timelines[g.Id]).ToArray();
        string At(int minute)
        {
            var frames = histories.SelectMany(t => t.Lane).Where(f => f.Minute == minute).ToArray();
            return frames.Length == 0 ? $"@{minute}: no saved samples" : $"@{minute} · {frames.Length} games: {frames.Average(f => f.Gold):+0;-0;0} gold · {frames.Average(f => f.Cs):+0.0;-0.0;0.0} CS · {frames.Average(f => f.Xp):+0;-0;0} XP";
        }
        EarlyComparison.Text = "Your account vs its same-role opponent · filtered games with saved timelines only\n" + At(10) + "\n" + At(15);
    }
    private void EventFilter_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing) RenderEvents(); }
    private void EventToggle_Changed(object sender, RoutedEventArgs e) { if (!_initializing) RenderEvents(); }
    private void RenderEvents()
    {
        if (Matches.SelectedItem is not PerformanceMatch match) return;
        if (_timeline?.DetailVersion < 2 || _timeline == null)
        {
            Events.ItemsSource = (_timeline?.Events ?? new()).Select(e => new EventRow("", e, "Legacy saved event"));
            EventSummary.Text = "Load or enrich the timeline to filter purchases, combat, objectives, vision and skill events."; return;
        }
        bool InWindow(ReviewEvent p) => EventWindow.SelectedIndex switch { 1 => p.Seconds < 900, 2 => p.Seconds >= 900 && p.Seconds < 1500, 3 => p.Seconds >= 1500, 4 => Math.Abs(p.Seconds - Replay.Value) <= 120, _ => true };
        var plays = _timeline.Plays.Where(p => (EventKind.SelectedIndex <= 0 || p.Category == EventKind.SelectedItem?.ToString()) &&
            (OnlyPlayer.IsChecked != true || Inspected is { } player && p.Involves(player.Id)) && InWindow(p)).ToArray();
        string Name(int id) => match.Players.FirstOrDefault(p => p.Id == id)?.Champion ?? (id == 0 ? "Environment" : "Player " + id);
        Events.ItemsSource = plays.Select(p =>
        {
            string action = p.Kind switch
            {
                "CHAMPION_KILL" => $"{Name(p.Actor)} killed {Name(p.Victim)}",
                "ITEM_PURCHASED" => $"{Name(p.Actor)} bought {CatalogName(p.Item, "item:")}",
                "ITEM_SOLD" => $"{Name(p.Actor)} sold {CatalogName(p.Item, "item:")}",
                "ITEM_DESTROYED" => $"{Name(p.Actor)} consumed/removed {CatalogName(p.Item, "item:")}",
                "ITEM_UNDO" => $"{Name(p.Actor)} undid item action · {CatalogName(p.BeforeItem, "item:")} → {CatalogName(p.Item, "item:")}",
                "SKILL_LEVEL_UP" => $"{Name(p.Actor)} leveled { (p.Skill is >= 1 and <= 4 ? new[] { "Q", "W", "E", "R" }[p.Skill - 1] : "skill " + p.Skill)}",
                "WARD_PLACED" => $"{Name(p.Actor)} placed a ward",
                "WARD_KILL" => $"{Name(p.Actor)} cleared a ward",
                _ => $"{(p.Team == 100 ? "Blue team" : p.Team == 200 ? "Red team" : Name(p.Actor))} · {p.Detail.Trim().Replace('_', ' ')}"
            };
            string assists = p.Assists.Count > 0 ? " · assists: " + string.Join(", ", p.Assists.Select(Name)) : "";
            return new EventRow(Clock(p.Seconds), action, p.Category + (p.Kind is "WARD_KILL" or "WARD_PLACED" ? " · " + p.Detail.Replace('_', ' ') : "") + assists);
        }).ToArray();
        EventSummary.Text = $"{plays.Length} of {_timeline.Plays.Count} saved events · chronological · {(OnlyPlayer.IsChecked == true ? "includes selected player's kills, deaths and assists" : "all players")}";
    }
}
