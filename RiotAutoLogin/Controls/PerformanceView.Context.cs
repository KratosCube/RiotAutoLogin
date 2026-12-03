using RiotAutoLogin.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private readonly EventTimeline _eventTimeline = new();
    private readonly PerformanceChart _contextGold = new() { Height = 250 }, _contextCs = new() { Height = 250 }, _contextXp = new() { Height = 250 };
    private ReviewMoment[] _contextMoments = Array.Empty<ReviewMoment>();
    private ReviewMoment? _selectedContextMoment;
    private string _contextIdentity = "";
    private bool _changingContext;
    private sealed record ContextEventRow(int Seconds, string Clock, string Title, string Detail, string Importance, string Timing, string Color, EventRow Visual)
    {
        public string ImportanceColor => Importance == "KEY EVENT" ? "#F4CA69" : Color;
    }

    private void InitializeMomentContext()
    {
        EventTimelineHost.Content = _eventTimeline;
        ContextGoldHost.Content = _contextGold; ContextCsHost.Content = _contextCs; ContextXpHost.Content = _contextXp;
        ContextScope.ItemsSource = new[] { "Key context", "Player + opponent", "All players" }; ContextScope.SelectedIndex = 0;
        ContextCategory.ItemsSource = new[] { "All categories", "Combat", "Objectives", "Items", "Vision", "Skills" }; ContextCategory.SelectedIndex = 0;
        ContextPadding.ItemsSource = new[] { "+ 1 min each side", "+ 2 min each side", "+ 3 min each side" }; ContextPadding.SelectedIndex = 0;
        _eventTimeline.CursorChanged += seconds => { Replay.Value = seconds; RenderFrame(); };
        _eventTimeline.MomentSelected += moment => ShowMomentContext(moment, false);
        _eventTimeline.TimeSelected += seconds => ShowMomentContext(CursorMoment(seconds), false);
    }
    private ReviewMoment CursorMoment(int seconds) => new(seconds, "Event context", "Inspect the observed events and resource changes around this game time.")
    { StartSeconds = Math.Max(0, seconds - 60), EndSeconds = Math.Min((Matches.SelectedItem as PerformanceMatch)?.Seconds ?? seconds, seconds + 60), Kind = "Cursor" };
    private void PrepareMomentContext(PerformanceMatch match, PerformancePlayer player)
    {
        _contextMoments = GameplayReview.Moments(match, player, Opponent, _timeline);
        ReviewMoments.ItemsSource = _contextMoments.OrderByDescending(m => m.Priority).Take(4).OrderBy(m => m.Seconds).ToArray();
        MomentsPanel.Visibility = _timeline?.DetailVersion >= 2 ? Visibility.Visible : Visibility.Collapsed;
        MomentsHint.Text = _contextMoments.Length == 0 ? "No automatic highlights in this sample. Explore the saved event timeline below." :
            $"{ReviewMoments.Items.Count} of {_contextMoments.Length} highlights · click to inspect the surrounding sequence and before / after values. All highlights are available below.";
        string identity = match.ReviewKey + "/" + player.Id + "/" + Opponent?.Id;
        bool reset = identity != _contextIdentity;
        _contextIdentity = identity;
        var retained = !reset && _selectedContextMoment != null ? _contextMoments.FirstOrDefault(m => m.Kind == _selectedContextMoment.Kind && m.Seconds == _selectedContextMoment.Seconds) : null;
        _selectedContextMoment = retained ?? _contextMoments.OrderByDescending(m => m.Priority).FirstOrDefault() ?? CursorMoment(0);
        _changingContext = true;
        ContextMomentMenu.ItemsSource = _contextMoments; ContextMomentMenu.SelectedItem = _contextMoments.Contains(_selectedContextMoment) ? _selectedContextMoment : null;
        _changingContext = false;
        if (_timeline?.DetailVersion < 2 || _timeline == null) { _selectedContextMoment = null; MomentExplorer.IsExpanded = false; ClearContextRange(); }
        else if (MomentExplorer.IsExpanded) RenderMomentContext(); else ClearContextRange();
    }
    private void ClearContextRange()
    {
        foreach (var chart in TimeCharts) { chart.HighlightStart = chart.HighlightEnd = null; chart.InvalidateVisual(); }
    }
    private void ShowMomentContext(ReviewMoment moment, bool reveal)
    {
        _selectedContextMoment = moment;
        _changingContext = true; ContextMomentMenu.SelectedItem = _contextMoments.FirstOrDefault(m => m == moment); _changingContext = false;
        Replay.Value = moment.Seconds; RenderFrame();
        MomentExplorer.IsExpanded = true; RenderMomentContext();
        if (reveal) MomentExplorer.BringIntoView(new Rect(0, 0, Math.Max(1, MomentExplorer.ActualWidth), 350));
    }
    private void MomentExplorer_Expanded(object sender, RoutedEventArgs e)
    {
        if (!_initializing && ReferenceEquals(e.Source, MomentExplorer)) RenderMomentContext();
    }
    private void MomentExplorer_Collapsed(object sender, RoutedEventArgs e) { if (!_initializing) ClearContextRange(); }
    private void ContextMoment_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_initializing && !_changingContext && ContextMomentMenu.SelectedItem is ReviewMoment moment) ShowMomentContext(moment, false);
    }
    private void ContextFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_initializing && !_changingContext) RenderMomentContext();
    }
    private void ContextHelp_Click(object sender, RoutedEventArgs e)
    {
        bool show = ContextHelpPanel.Visibility != Visibility.Visible;
        ContextHelpPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ContextHelpButton.Content = show ? "Hide guide" : "How to read";
    }
    private void ContextCursor_Click(object sender, RoutedEventArgs e) => ShowMomentContext(CursorMoment((int)Replay.Value), false);
    private void ContextEvent_Click(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.Button)sender).Tag is int seconds) { Replay.Value = seconds; RenderFrame(); }
    }
    private void RenderMomentContext()
    {
        if (!MomentExplorer.IsExpanded || _selectedContextMoment == null || Matches.SelectedItem is not PerformanceMatch match || Inspected is not { } player) return;
        var moment = _selectedContextMoment;
        var context = ContextAnalysis.Describe(match, player, Opponent, _timeline, moment, (Math.Max(0, ContextPadding.SelectedIndex) + 1) * 60);
        ContextTitle.Text = moment.Title;
        ContextAnalysisWindow.Text = $"{Clock(moment.StartSeconds)} – {Clock(moment.EndSeconds)}";
        ContextEventWindow.Text = $"{Clock(context.Start)} – {Clock(context.End)}";
        var gold = context.Resources.First(r => r.Metric == "Gold earned");
        ContextPlayerPortrait.Champion = player.Champion; ContextOpponentPortrait.Champion = Opponent?.Champion ?? "";
        ContextPlayerName.Text = player.Champion; ContextOpponentName.Text = Opponent?.Champion ?? "Opponent";
        ContextPlayerGold.Text = gold.PlayerLabel; ContextOpponentGold.Text = gold.OpponentLabel; ContextGoldChange.Text = gold.ChangeLabel;
        ContextGoldChange.Foreground = gold.Change is > 0 ? new SolidColorBrush(Color.FromRgb(73, 198, 179)) : gold.Change is < 0 ? new SolidColorBrush(Color.FromRgb(242, 165, 133)) :
            (Brush)FindResource(gold.Change.HasValue ? "TextColorBrush" : "MutedTextBrush");
        ContextGoldSamples.Text = context.SampleStart.HasValue ? $"Data at {Clock(context.SampleStart.Value)} → {Clock(context.SampleEnd!.Value)}" + (context.Sparse ? " · sparse data" : "") : "Comparable data unavailable";
        ContextResources.ItemsSource = context.Resources;
        ContextSampleInfo.Text = context.SampleStart.HasValue ? $"Resource snapshots {Clock(context.SampleStart.Value)} → {Clock(context.SampleEnd!.Value)}. Lead = {player.Champion} minus {Opponent?.Champion ?? "opponent"}." +
            (context.Sparse ? " Sparse snapshots: gaps exceed 2 minutes; short-term timing is unavailable." : "") : "No comparable nearby resource snapshots; — means unavailable.";
        ContextTeamEconomy.Text = context.Economy;
        ContextFacts.Text = $"In the analysis interval: {context.Combat}\n{context.Objectives} · {context.Vision}";
        int scope = Math.Max(0, ContextScope.SelectedIndex);
        string category = ContextCategory.SelectedIndex <= 0 ? "" : ContextCategory.SelectedItem?.ToString() ?? "";
        var events = ContextAnalysis.Events(match, player, Opponent, _timeline, context.Start, context.End, scope, category);
        ContextEvents.ItemsSource = events.Select(p =>
        {
            var row = FormatEvent(match, p); bool important = ContextAnalysis.Important(p, player, Opponent);
            string timing = p.Seconds < moment.StartSeconds ? "Before" : p.Seconds > moment.EndSeconds ? "After" : "In interval";
            string side = p.Team == 100 ? "Blue" : p.Team == 200 ? "Red" : "";
            return new ContextEventRow(p.Seconds, row.Clock, row.Title, side + (side.Length > 0 ? " · " : "") + row.Detail,
                important ? "KEY EVENT" : p.Category.ToUpperInvariant(), timing, p.Team == 100 ? "#5AC1F4" : p.Team == 200 ? "#F2A585" : "#A7B7CA", row);
        }).ToArray();
        ContextEventCount.Text = events.Length == 0 ? "No saved events match this time range and filter. Try All players / All categories." :
            $"{events.Length} events · chronological · KEY EVENT marks player/opponent combat or major objectives. Ward events describe time, not map proximity.";
        _eventTimeline.Events = ContextAnalysis.Events(match, player, Opponent, _timeline, 0, match.Seconds, scope, category);
        _eventTimeline.Moments = _contextMoments; _eventTimeline.SelectedMoment = moment; _eventTimeline.Duration = match.Seconds;
        _eventTimeline.PlayerId = player.Id; _eventTimeline.OpponentId = Opponent?.Id ?? 0; _eventTimeline.PlayerTeam = player.Team;
        _eventTimeline.CursorSeconds = Replay.Value; _eventTimeline.RangeStart = moment.StartSeconds; _eventTimeline.RangeEnd = moment.EndSeconds; _eventTimeline.InvalidateVisual();
        var frames = (_timeline?.Frames ?? new()).Where(f => f.Seconds >= context.Start && f.Seconds <= context.End).OrderBy(f => f.Seconds).ToArray();
        var charts = new[] { _contextGold, _contextCs, _contextXp };
        for (int metric = 0; metric < charts.Length; metric++)
        {
            int? Value(ReviewPlayerFrame? f) => metric switch { 1 => f?.Cs, 2 => f?.Xp, _ => f?.Gold };
            var chart = charts[metric];
            chart.Values = frames.Select(f =>
            {
                int? a = Value(f.Players.FirstOrDefault(p => p.Id == player.Id)), b = Value(f.Players.FirstOrDefault(p => p.Id == Opponent?.Id));
                return a.HasValue && b.HasValue ? (double)(a.Value - b.Value) : double.NaN;
            }).ToArray();
            chart.Average = Array.Empty<double>(); chart.XValues = frames.Select(f => f.Seconds / 60.0).ToArray();
            chart.Labels = frames.Select(f => "At " + Clock(f.Seconds)).ToArray();
            chart.SeriesName = "Player − opponent"; chart.Unit = new[] { "Gold lead", "CS lead", "XP lead" }[metric]; chart.XLabel = "Game time (minutes)";
        }
        foreach (var chart in TimeCharts) { chart.HighlightStart = moment.StartSeconds / 60.0; chart.HighlightEnd = moment.EndSeconds / 60.0; chart.InvalidateVisual(); }
        RenderFrame();
    }
}
