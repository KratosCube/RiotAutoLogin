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
    private sealed record EventRow(string Clock, string Title, string Detail)
    {
        public int? Seconds { get; init; }
        public string Champion { get; init; } = "";
        public string Victim { get; init; } = "";
        public string Patch { get; init; } = "";
        public int Item { get; init; }
        public string Symbol { get; init; } = "";
        public string Category { get; init; } = "";
        public string Color { get; init; } = "#A7B7CA";
        public Visibility ChampionVisibility => Champion.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility VictimVisibility => Victim.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ItemVisibility => Item > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SymbolVisibility => Item > 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    private (PerformanceMatch Match, PerformanceTimeline Timeline, Dictionary<string, string> Catalog, int Count)? _eventIdentity;
    private Dictionary<ReviewEvent, EventRow> _formattedEvents = new();
    private bool _changingPlayer, _searchPending;
    private readonly System.Windows.Threading.DispatcherTimer _librarySearch = new(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
    private Dictionary<string, string> _catalog = new();
    private PerformancePlayer? _buildPlayer;
    private string _catalogMatch = "";
    private PerformancePlayer? Inspected => (ReviewPlayer.SelectedItem as PlayerChoice)?.Player;
    private PerformancePlayer? Opponent => (ReviewOpponent.SelectedItem as PlayerChoice)?.Player;

    private void Library_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_initializing && !_rendering) { _searchPending = true; _librarySearch.Stop(); _librarySearch.Start(); }
    }
    internal void FlushLibrarySearch() { _librarySearch.Stop(); if (_searchPending) RenderLibrary(); }
    private void Outcome_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing && !_rendering) RenderLibrary(); }
    internal int LibraryBuildCount { get; private set; }
    private void RenderLibrary()
    {
        LibraryBuildCount++;
        _librarySearch.Stop(); _searchPending = false;
        string? selected = (Matches.SelectedItem as PerformanceMatch)?.ReviewKey;
        string search = MatchSearch.Text.Trim();
        var library = _filtered.Where(g => (MatchOutcome.SelectedIndex != 1 || g.Own.Win) && (MatchOutcome.SelectedIndex != 2 || !g.Own.Win) &&
            (search.Length == 0 || g.Id.Contains(search, StringComparison.OrdinalIgnoreCase) || g.SourceLabel.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            g.Players.Any(p => p.Champion.Contains(search, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))))
            .Reverse().ToArray();
        _rendering = true; Matches.ItemsSource = library; Matches.SelectedItem = library.FirstOrDefault(g => g.ReviewKey == selected); _rendering = false;
        LibraryCount.Text = $"{library.Length} saved games · newest first" + (_selectedAccounts.Count > 1 ? $" · {library.Select(g => g.Id).Distinct().Count()} unique matches" : "");
        ReviewEmpty.Visibility = library.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_reviewOpen && Matches.SelectedItem is PerformanceMatch match) RenderMatch(match);
        else if (_reviewOpen) ShowHistory();
    }
    private void BackToHistory_Click(object sender, RoutedEventArgs e) => ShowHistory();
    private void ShowHistory()
    {
        bool restoreLibrary=replayOutsideFilters;replayOutsideFilters=false;CloseMatchReplay();
        _reviewOpen = false; HistoryPanel.Visibility = Visibility.Visible; ReviewPanel.Visibility = Visibility.Collapsed;
        UpdateWorkspace();if(restoreLibrary)RenderLibrary();
        if (Matches.SelectedItem is { } selected) { Matches.ScrollIntoView(selected); Matches.Focus(); }
    }
    private void HistoryReview_Click(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.Button)sender).Tag is PerformanceMatch match) OpenMatch(match);
    }
    private void History_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Matches, e.OriginalSource as DependencyObject) is DataGridRow && Matches.SelectedItem is PerformanceMatch match) OpenMatch(match);
    }
    private void History_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        FlushLibrarySearch();
        if (Matches.SelectedItem is PerformanceMatch match) { OpenMatch(match); e.Handled = true; }
    }
    private void Recent_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing && !_rendering && RecentMatches.SelectedItem is PerformanceMatch match) OpenMatch(match); }
    private void OpenMatch(PerformanceMatch match)
    {
        ++replayOpenGeneration;ReplayViewerHost.Visibility=Visibility.Collapsed;
        // Browsing keeps the user's search/result context. A chart shortcut
        // only clears those filters when they would hide its exact match ID.
        if (!Matches.Items.Cast<PerformanceMatch>().Any(g => g.ReviewKey == match.ReviewKey))
        {
            MatchSearch.Text = ""; MatchOutcome.SelectedIndex = 0; FlushLibrarySearch();
        }
        _rendering = true;
        Matches.SelectedItem = Matches.Items.Cast<PerformanceMatch>().FirstOrDefault(g => g.ReviewKey == match.ReviewKey);
        _rendering = false;
        _reviewOpen = true; HistoryPanel.Visibility = Visibility.Collapsed; ReviewPanel.Visibility = Visibility.Visible;
        Workspace.SelectedItem = ReviewTab;
        RenderMatch(match); UpdateWorkspace(); ReviewScroll.ScrollToTop();
    }
    private void Newer_Click(object sender, RoutedEventArgs e) { if (Matches.SelectedIndex > 0) Matches.SelectedIndex--; }
    private void OlderMatch_Click(object sender, RoutedEventArgs e) { if (Matches.SelectedIndex < Matches.Items.Count - 1) Matches.SelectedIndex++; }
    private void Match_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _rendering) return;
        if (_reviewOpen && Matches.SelectedItem is PerformanceMatch match) { RenderMatch(match); ReviewScroll.ScrollToTop(); }
    }
    private void RenderMatch(PerformanceMatch match)
    {
        Detail.Visibility = Visibility.Visible;
        _changingPlayer = true;
        int playerId = _catalogMatch == match.ReviewKey ? Inspected?.Id ?? match.OwnId : match.OwnId;
        ReviewPlayer.ItemsSource = match.Players.Select(p => new PlayerChoice(p, $"{(p.Id == match.OwnId ? "You · " : "")}{p.Champion} · {GameplayReview.RoleName(p.Role)}")).ToArray();
        ReviewPlayer.SelectedItem = ReviewPlayer.Items.Cast<PlayerChoice>().FirstOrDefault(p => p.Player?.Id == playerId) ?? ReviewPlayer.Items.Cast<PlayerChoice>().First();
        BlueTeam.ItemsSource = match.Players.Where(p => p.Team == 100).ToArray(); RedTeam.ItemsSource = match.Players.Where(p => p.Team == 200).ToArray();
        _changingPlayer = false;
        if (_catalogMatch != match.ReviewKey) { _catalog = new(); _catalogMatch = match.ReviewKey; Replay.Value = 0; }
        Objectives.Text = string.Join("\n", match.Objectives);
        NewerMatch.IsEnabled = Matches.SelectedIndex > 0; OlderMatch.IsEnabled = Matches.SelectedIndex < Matches.Items.Count - 1;
        _timeline = _history.Timelines.GetValueOrDefault(match.ReviewKey);
        UpdateOpponent(); DisplayTimeline(); RenderPlayers(); EnsureMatchReplay(match);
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
        var choices = new[] { new PlayerChoice(null, "No role opponent") }.Concat(match.Players.Where(p => p.Team != player.Team).Select(p => new PlayerChoice(p, $"{p.Champion} · {GameplayReview.RoleName(p.Role)}"))).ToArray();
        ReviewOpponent.ItemsSource = choices;
        int? opponent = GameplayReview.HasLane(match) ? MatchReview.RoleOpponent(match, player)?.Id : null;
        ReviewOpponent.SelectedItem = choices.FirstOrDefault(c => c.Player?.Id == opponent) ?? choices[0];
        _changingPlayer = false;
    }
    private void ReviewOpponent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _changingPlayer) return;
        RenderPlayers(); DrawLane(); RenderFrame();
    }
    private void ResetPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (Matches.SelectedItem is PerformanceMatch match) ReviewPlayer.SelectedItem = ReviewPlayer.Items.Cast<PlayerChoice>().FirstOrDefault(p => p.Player?.Id == match.OwnId);
    }
    private void Moment_Click(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.Button)sender).Tag is ReviewMoment moment)
        {
            ShowMomentContext(moment, true);
            EventWindow.SelectedIndex = 4; OnlyPlayer.IsChecked = true;
        }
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
    private void RenderBars()
    {
        if (Matches.SelectedItem is not PerformanceMatch match) return;
        BarRow[] Rows(Func<PerformancePlayer, double> value)
        {
            double maximum = Math.Max(1, match.Players.Max(value));
            return match.Players.OrderBy(p => p.Team).ThenByDescending(value).Select(p => new BarRow(p,
                (p.Id == match.OwnId ? "You · " : "") + p.Champion, p.Name + " · " + p.Role, value(p), maximum,
                p.Team == 100 ? "#5AC1F4" : "#F2A585")).ToArray();
        }
        PlayerBars.ItemsSource = Rows(p => p.Damage); GoldBars.ItemsSource = Rows(p => p.Gold); VisionBars.ItemsSource = Rows(p => p.Vision);
    }
    private void RenderPlayers()
    {
        if (Matches.SelectedItem is not PerformanceMatch match || Inspected is not { } player) return;
        DetailPortrait.Champion = player.Champion; UpdateComparisonArtwork(player, Opponent);
        DetailTitle.Text = (player.Id == match.OwnId ? "You · " : "") + player.Champion + " · " + GameplayReview.RoleName(player.Role);
        MatchResult.Text = (player.Win ? "VICTORY" : "DEFEAT") + " · " + DateTimeOffset.FromUnixTimeSeconds(match.Started).LocalDateTime.ToString("g");
        MatchResult.Foreground = new SolidColorBrush(player.Win ? Color.FromRgb(90, 193, 244) : Color.FromRgb(242, 165, 133));
        DetailStats.Text = $"{player.KdaLabel} · {match.DurationLabel} · {match.QueueLabel} · patch {match.Patch}";
        DetailStats.ToolTip = match.Id;
        PlayerContext.Text = match.SourceLabel + (player.Id != match.OwnId ? " · inspecting " + player.Name + " (" + GameplayReview.RoleName(player.Role) + ")" : "")
            + (Opponent == null ? " · Choose an opponent to compare" : "");
        PlayerContext.ToolTip = player.Name + (Opponent is { } enemy ? $" vs {enemy.Name} · {enemy.Champion} ({GameplayReview.RoleName(enemy.Role)})" : " · No unique role opponent");
        ResetPlayer.Visibility = player.Id == match.OwnId ? Visibility.Collapsed : Visibility.Visible;
        RoleFocus.Text = GameplayReview.Focus(match, player);
        GameplayCards.ItemsSource = GameplayReview.Cards(match, player, Opponent, _timeline);
        PrepareMomentContext(match, player);
        PhaseGrid.ItemsSource = GameplayReview.Phases(match, player, _timeline);
        ReviewNotes.ItemsSource = player.Id == match.OwnId ? MatchReview.Insights(match, _filtered) : Array.Empty<ReviewInsight>();
        _changingPlayer = true;
        BlueTeam.SelectedItem = player.Team == 100 ? player : null; RedTeam.SelectedItem = player.Team == 200 ? player : null;
        _changingPlayer = false;
        ReviewStats.ItemsSource = MatchReview.Stats(match, player, Opponent);
        RenderBars(); RenderVision(match, player, Opponent); ShowBuild(match, player);
    }
    private async void ShowBuild(PerformanceMatch match, PerformancePlayer player)
    {
        _buildPlayer = player; WriteBuild(player);
        if (_fixture) return;
        var names = await PerformanceAssets.NamesAsync(match.Patch).ConfigureAwait(false);
        await OnArtworkDispatcher(() =>
        {
            if (!ReferenceEquals(_buildPlayer, player) || _lifetime.IsCancellationRequested || (Matches.SelectedItem as PerformanceMatch)?.ReviewKey != match.ReviewKey) return;
            _catalog = names; WriteBuild(player); RenderEvents(); RenderMomentContext();
        });
    }
    private string CatalogName(int id, string kind) => id == 0 ? "none" : _catalog.TryGetValue(kind + id, out var name) ? name :
        (kind == "item:" ? "Item " : kind == "rune:" ? "Rune " : "Spell ") + id;
    private void WriteBuild(PerformancePlayer player)
    {
        if (Matches.SelectedItem is not PerformanceMatch match) return;
        AssetTile[] Tiles(IEnumerable<int> ids, string kind) => ids.Where(id => id > 0).Select(id => new AssetTile(match.Patch, kind, id, CatalogName(id, kind + ":") + " · ID " + id)).ToArray();
        BuildPortrait.Champion = player.Champion;
        BuildDetails.Text = player.Champion + " · " + player.Name;
        BuildItems.ItemsSource = Tiles(player.Items, "item"); BuildRunes.ItemsSource = Tiles(player.Runes, "rune");
        BuildSpells.ItemsSource = Tiles(new[] { player.Spell1 ?? 0, player.Spell2 ?? 0 }, "spell");
        ItemLoadoutHint.Text = player.Items.Count == 0 ? "No recorded final items" : "Final items";
        RuneLoadoutHint.Text = player.Runes.Count == 0 ? "No recorded runes" : "Recorded runes";
        SpellLoadoutHint.Text = player.Spell1.HasValue || player.Spell2.HasValue ? "Summoner spells" : "No recorded summoner spells";
        RenderPurchases(match, player, Opponent);
    }
    private void DisplayTimeline()
    {
        bool enriched = _timeline?.DetailVersion >= 2;
        var match = Matches.SelectedItem as PerformanceMatch;
        bool complete = enriched && match?.DetailVersion >= 2;
        EarlyStatus.Text = complete ? "Saved analysis" : _timeline == null ? "Timeline not downloaded" : "Older summary · complete the analysis for missing details";
        EarlyStatus.Visibility = complete ? Visibility.Collapsed : Visibility.Visible;
        EarlyStatus.ToolTip = complete ? "Charts and events are saved locally and work offline." : "Complete match analysis downloads this game's missing timeline or match details and reuses them on later visits.";
        LoadTimeline.IsEnabled = !complete && _work == null;
        DetailActions.Visibility = complete ? Visibility.Collapsed : Visibility.Visible;
        TimelineSection.Visibility = _timeline == null ? Visibility.Collapsed : Visibility.Visible;
        ProgressionGrid.Visibility = enriched ? Visibility.Visible : Visibility.Collapsed;
        LaneHelp.Text = Inspected?.Role == "JUNGLE" ? "Resources vs opposing jungler" : !GameplayReview.HasLane(match!) ? "Player comparison · no standard lanes in this mode" : "Positive differences = player ahead · one shared game clock";
        Replay.IsEnabled = _timeline?.Frames.Count > 0;
        Replay.Maximum = (Matches.SelectedItem as PerformanceMatch)?.Seconds ?? 1; Replay.SmallChange = 60; Replay.LargeChange = 300;
        var frames = _timeline?.Frames ?? new();
        _teamGold.Values = frames.Select(f => f.BlueGold.HasValue ? (double)f.BlueGold.Value : double.NaN).ToArray();
        _teamGold.Average = frames.Select(f => f.RedGold.HasValue ? (double)f.RedGold.Value : double.NaN).ToArray();
        _teamGold.XValues = frames.Select(f => f.Seconds / 60.0).ToArray(); _teamGold.Labels = frames.Select(f => "At " + Clock(f.Seconds)).ToArray();
        _teamGold.SeriesName = "Blue"; _teamGold.AverageName = "Red"; _teamGold.Unit = "Team gold (total)"; _teamGold.XLabel = "Game time (minutes)";
        _teamGold.Markers = (_timeline?.Plays ?? new()).Where(p => p.Kind is "ELITE_MONSTER_KILL" or "BUILDING_KILL").Select(p =>
            new ChartMarker(p.Seconds / 60.0, Clock(p.Seconds) + " · " + (p.Team == 100 ? "Blue" : p.Team == 200 ? "Red" : "Unknown team") + " · " +
                (p.Kind == "ELITE_MONSTER_KILL" ? ObjectiveName(p.Detail) : BuildingName(p.Detail)), p.Kind, p.Team)).ToArray();
        _teamGold.InvalidateVisual();
        _teamLead.Values = frames.Select(f => f.BlueGold.HasValue && f.RedGold.HasValue ? (double)(f.BlueGold.Value - f.RedGold.Value) : double.NaN).ToArray();
        _teamLead.Average = Array.Empty<double>(); _teamLead.XValues = _teamGold.XValues; _teamLead.Labels = _teamGold.Labels;
        _teamLead.SeriesName = "Blue − red"; _teamLead.Unit = "Team gold lead"; _teamLead.XLabel = "Game time (minutes)";
        _teamLead.Markers = _teamGold.Markers; _teamLead.InvalidateVisual();
        if(replayReviewKey!=null&&replayReviewKey==match?.ReviewKey)replayViewer?.UseAnalysisContext(match!,_timeline);
        DrawLane(); RenderEvents(); RenderFrame();
    }
    private static string Clock(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";
    private static string BuildingName(string detail)
    {
        string lane = detail.StartsWith("TOP", StringComparison.OrdinalIgnoreCase) ? "Top " :
            detail.StartsWith("MID", StringComparison.OrdinalIgnoreCase) ? "Mid " : detail.StartsWith("BOT", StringComparison.OrdinalIgnoreCase) ? "Bot " : "";
        return lane + (detail.Contains("INHIBITOR", StringComparison.OrdinalIgnoreCase) ? "inhibitor" : "turret");
    }
    private (int Seconds, double Value)[] LaneValues(int metric)
    {
        if (_timeline == null || Inspected is not { } player || Opponent is not { } opponent) return Array.Empty<(int, double)>();
        if (_timeline.DetailVersion < 2)
        {
            if (Matches.SelectedItem is not PerformanceMatch match || player.Id != match.OwnId || MatchReview.RoleOpponent(match, player)?.Id != opponent.Id) return Array.Empty<(int, double)>();
            return _timeline.Lane.Select(f => (f.Seconds, (double)(metric switch { 1 => f.Cs, 2 => f.Xp, _ => f.Gold }))).ToArray();
        }
        int? Value(ReviewPlayerFrame? f) => metric switch { 1 => f?.Cs, 2 => f?.Xp, _ => f?.Gold };
        return _timeline.Frames.Select(f =>
        {
            int? own = Value(f.Players.FirstOrDefault(p => p.Id == player.Id)), enemy = Value(f.Players.FirstOrDefault(p => p.Id == opponent.Id));
            return (f.Seconds, own.HasValue && enemy.HasValue ? (double)(own.Value - enemy.Value) : double.NaN);
        }).ToArray();
    }
    private void DrawLane()
    {
        LaneHelp.Text = Inspected?.Role == "JUNGLE" ? "Comparison with the opposing jungler. This describes resources, not a lane matchup." : Matches.SelectedItem is PerformanceMatch game && !GameplayReview.HasLane(game) ? "Manual player comparison; this mode has no standard lane matchup." : "Selected player and opponent on the same time axis. Values appear below each chart; positive differences mean a player lead.";
        var charts = new[] { _lane, _csLane, _xpLane };
        var units = new[] { "Gold lead", "CS lead", "XP lead" };
        for (int metric = 0; metric < charts.Length; metric++)
        {
            var chart = charts[metric]; var values = LaneValues(metric);
            chart.Values = values.Select(f => f.Value).ToArray(); chart.Average = Array.Empty<double>();
            chart.XValues = values.Select(f => f.Seconds / 60.0).ToArray(); chart.Labels = values.Select(f => "At " + Clock(f.Seconds)).ToArray();
            chart.SeriesName = "Player − enemy"; chart.XLabel = "Game time (minutes)"; chart.Unit = units[metric]; chart.InvalidateVisual();
        }
        if (Matches.SelectedItem is PerformanceMatch match && Inspected is { } player)
        {
            Early10.Content = GameplayReview.Checkpoint(match, player, Opponent, _timeline, 10);
            Early15.Content = GameplayReview.Checkpoint(match, player, Opponent, _timeline, 15);
        }
        var frames = _timeline?.Frames ?? new();
        foreach (var pair in new[] { (Chart: _level, Level: true), (Chart: _experience, Level: false) })
        {
            double Value(ReviewFrame frame, PerformancePlayer? player)
            {
                var f = frame.Players.FirstOrDefault(p => p.Id == player?.Id);
                return (pair.Level ? f?.Level : f?.Xp) is { } value ? value : double.NaN;
            }
            var chart = pair.Chart;
            chart.Values = frames.Select(f => Value(f, Inspected)).ToArray(); chart.Average = frames.Select(f => Value(f, Opponent)).ToArray();
            chart.XValues = frames.Select(f => f.Seconds / 60.0).ToArray(); chart.Labels = frames.Select(f => "At " + Clock(f.Seconds)).ToArray();
            chart.SeriesName = Inspected?.Champion ?? "Player"; chart.AverageName = Opponent?.Champion ?? "Opponent";
            chart.Unit = pair.Level ? "Level" : "Total experience (XP)"; chart.XLabel = "Game time (minutes)"; chart.InvalidateVisual();
        }
    }
    private void Replay_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_initializing) { if(!syncReplayClock&&replayReviewKey!=null&&replayReviewKey==(Matches.SelectedItem as PerformanceMatch)?.ReviewKey)replayViewer?.Seek(Replay.Value,true); RenderFrame(); if (EventWindow.SelectedIndex == 4) RenderEvents(); } }
    private void RenderFrame()
    {
        if(replayReviewKey!=null&&replayReviewKey==(Matches.SelectedItem as PerformanceMatch)?.ReviewKey)replayViewer?.Seek(Replay.Value);
        var frames = _timeline?.Frames ?? new();
        foreach (var chart in TimeCharts) chart.SelectAtOrBefore(Replay.Value / 60.0);
        var frame = frames.LastOrDefault(f => f.Seconds <= Replay.Value + .001);
        _purchaseTimeline.CursorSeconds = Replay.Value; _purchaseTimeline.InvalidateVisual();
        _eventTimeline.CursorSeconds = Replay.Value; _eventTimeline.InvalidateVisual();
        GameTime.Text = Clock((int)Replay.Value);
        if (frame == null) { FrameStatus.Text = "No saved sample at this time."; return; }
        // Exact player values already live beneath their linked graphs.
        FrameStatus.Text = $"Resources sampled at {Clock(frame.Seconds)}";

    }
    private void EventFilter_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing) RenderEvents(); }
    private void EventToggle_Changed(object sender, RoutedEventArgs e) { if (!_initializing) RenderEvents(); }
    private EventRow FormatEvent(PerformanceMatch match, ReviewEvent p)
    {
        string Name(int id) => match.Players.FirstOrDefault(player => player.Id == id)?.Champion ?? (id == 0 ? "Environment" : "Player " + id);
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
            return new EventRow(Clock(p.Seconds), action, (p.Kind is "WARD_KILL" or "WARD_PLACED" ? p.Detail.Replace('_', ' ') : "") + assists)
            {
                Seconds = p.Seconds, Champion = match.Players.FirstOrDefault(player => player.Id == p.Actor)?.Champion ?? "",
                Victim = p.Kind == "CHAMPION_KILL" ? match.Players.FirstOrDefault(player => player.Id == p.Victim)?.Champion ?? "" : "",
                Patch = match.Patch, Item = p.Category == "Items" ? (p.Kind == "ITEM_UNDO" && p.BeforeItem > 0 ? p.BeforeItem : p.Item) : 0,
                Symbol = p.Kind + " " + p.Detail, Category = p.Category,
                Color = p.Team == 100 ? "#5AC1F4" : p.Team == 200 ? "#F2A585" : "#A7B7CA"
            };
    }
    private void MatchEvent_Click(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.Button)sender).Tag is EventRow { Seconds: { } seconds }) { Replay.Value = seconds; RenderFrame(); }
    }
    private void RenderEvents()
    {
        if (Matches.SelectedItem is not PerformanceMatch match) return;
        if (_timeline?.DetailVersion < 2 || _timeline == null)
        {
            Events.ItemsSource = (_timeline?.Events ?? new()).Select(e => new EventRow("", e, "Saved event"));
            EventSummary.Text = "Complete match analysis to explore purchases, fights, objectives and wards."; return;
        }
        var eventIdentity = (match, _timeline, _catalog, _timeline.Plays.Count);
        if (_eventIdentity != eventIdentity)
        {
            _eventIdentity = eventIdentity;
            _formattedEvents = _timeline.Plays.Distinct().ToDictionary(p => p, p => FormatEvent(match, p));
        }
        bool InWindow(ReviewEvent p) => EventWindow.SelectedIndex switch { 1 => p.Seconds < 900, 2 => p.Seconds >= 900 && p.Seconds < 1500, 3 => p.Seconds >= 1500, 4 => Math.Abs(p.Seconds - Replay.Value) <= 120, _ => true };
        var plays = _timeline.Plays.Where(p => (EventKind.SelectedItem?.ToString() == "Key events" ? p.Category is "Combat" or "Objectives" : EventKind.SelectedIndex <= 0 || p.Category == EventKind.SelectedItem?.ToString()) &&
            (OnlyPlayer.IsChecked != true || Inspected is { } player && p.Involves(player.Id)) && InWindow(p)).ToArray();
        Events.ItemsSource = plays.Select(p => _formattedEvents[p]).ToArray();
        EventSummary.Text = $"{plays.Length} of {_timeline.Plays.Count} saved events · chronological · click to inspect · {(OnlyPlayer.IsChecked == true ? "includes selected player's kills, deaths and assists" : "all players")}";
    }
}
