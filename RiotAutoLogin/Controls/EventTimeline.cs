using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// A bounded-density time atlas. Every event remains in its cluster and the
// chronological context list; dense rows never create thousands of UI elements.
internal sealed class EventTimeline : FrameworkElement
{
    private readonly DrawingViewport _viewport;
    internal ReviewEvent[] Events { get; set; } = Array.Empty<ReviewEvent>();
    internal ReviewMoment[] Moments { get; set; } = Array.Empty<ReviewMoment>();
    internal int Duration { get; set; } = 1;
    internal int PlayerId { get; set; }
    internal int OpponentId { get; set; }
    internal int PlayerTeam { get; set; }
    internal double CursorSeconds { get; set; }
    internal int? RangeStart { get; set; }
    internal int? RangeEnd { get; set; }
    internal Rect PlotBounds { get; private set; }
    internal ReviewMoment? SelectedMoment { get; set; }
    internal int DisplayedHighlightCount => _hits.Sum(h => h.Highlights?.Length ?? (h.Moment == null ? 0 : 1));
    internal int ClusterCount => _hits.Count;
    internal Rect[] MultiHighlightBounds => _hits.Where(h => h.Highlights?.Length > 1).Select(h => h.Bounds).ToArray();
    internal Rect[] HitBounds => _hits.Select(h => h.Bounds).ToArray();
    internal event Action<ReviewMoment>? MomentSelected;
    internal event Action<int>? TimeSelected;
    internal event Action<int>? CursorChanged;
    private sealed record Hit(Rect Bounds, ReviewMoment? Moment, ReviewEvent[] Events, ReviewMoment[]? Highlights = null);
    private readonly List<Hit> _hits = new();
    private int _hover = -1;
    private Point? _hoverPoint;
    private readonly record struct SceneKey(Size Size, double Dpi, string Culture, Brush Foreground, Brush Muted,
        ReviewEvent[] Events, ReviewMoment[] Moments, int Duration, int Player, int Opponent, int? Start, int? End, ReviewMoment? Selected);
    private SceneKey? _sceneKey;
    private DrawingGroup? _scene;
    internal int SceneBuildCount { get; private set; }
    private int[] _times = Array.Empty<int>();
    private static readonly string[] Rows = { "Highlights", "Fights", "Objectives", "Vision", "Build / skills" };
    internal EventTimeline()
    {
        _viewport = new DrawingViewport(this);
        Height = 266; MinWidth = 280; Focusable = true; ClipToBounds = true;
        AutomationProperties.SetName(this, "Match event timeline with highlighted analysis intervals");
        AutomationProperties.SetHelpText(this, "Click a highlight or event cluster to inspect its context. Left/Right moves between recorded event times; Enter opens context. Details stay below the timeline.");
        MouseMove += (_, e) => { var p = e.GetPosition(this); _hoverPoint = p; int next = _hits.FindIndex(h => h.Bounds.Contains(p)); if (next != _hover) { _hover = next; InvalidateVisual(); } };
        MouseLeave += (_, _) => { _hoverPoint = null; _hover = -1; InvalidateVisual(); };
        MouseLeftButtonDown += (_, e) => { if (ChooseAt(e.GetPosition(this))) { Focus(); e.Handled = true; } };
        KeyDown += (_, e) =>
        {
            if (_times.Length == 0) return;
            int at = Array.BinarySearch(_times, (int)CursorSeconds); if (at < 0) at = Math.Clamp(~at, 0, _times.Length - 1);
            if (e.Key is Key.Left or Key.Right or Key.Home or Key.End)
            {
                int next = e.Key == Key.Home ? 0 : e.Key == Key.End ? _times.Length - 1 : Math.Clamp(at + (e.Key == Key.Left ? -1 : 1), 0, _times.Length - 1);
                CursorSeconds = _times[next]; CursorChanged?.Invoke(_times[next]); InvalidateVisual(); e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                var moment = Moments.Where(m => m.Seconds == _times[at]).OrderByDescending(m => m.Priority).FirstOrDefault();
                if (moment != null) MomentSelected?.Invoke(moment); else TimeSelected?.Invoke(_times[at]); e.Handled = true;
            }
        };
    }
    internal bool ChooseAt(Point point)
    {
        var hit = _hits.FirstOrDefault(h => h.Bounds.Contains(point));
        if (hit == null)
        {
            if (!PlotBounds.Contains(point)) return false;
            int time = (int)Math.Round(Math.Clamp((point.X - PlotBounds.Left) / PlotBounds.Width, 0, 1) * Math.Max(1, Duration));
            TimeSelected?.Invoke(time); return true;
        }
        if (hit.Moment != null)
        {
            var group = hit.Highlights ?? new[] { hit.Moment };
            int current = Array.FindIndex(group, m => m == SelectedMoment);
            MomentSelected?.Invoke(group[current < 0 ? 0 : (current + 1) % group.Length]);
        }
        else if (hit.Events.Length > 0)
        {
            double seconds = (point.X - PlotBounds.Left) / PlotBounds.Width * Math.Max(1, Duration);
            TimeSelected?.Invoke(hit.Events.OrderBy(e => Math.Abs(e.Seconds - seconds)).First().Seconds);
        }
        return true;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); if (_scene == null || _viewport.CanDraw()) DrawTo(dc);
    }
    internal void DrawTo(DrawingContext dc, bool rebuildScene = false)
    {
        if (ActualWidth < 220) return;
        Brush foreground = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string value, Brush brush, int size = 11) => new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var key = new SceneKey(RenderSize, VisualTreeHelper.GetDpi(this).PixelsPerDip, CultureInfo.CurrentCulture.Name, foreground, muted,
            Events, Moments, Duration, PlayerId, OpponentId, RangeStart, RangeEnd, SelectedMoment);
        if (rebuildScene || _scene == null || key != _sceneKey)
        {
            _scene = new DrawingGroup(); _sceneKey = key; _hits.Clear();
            using (var scene = _scene.Open()) DrawScene(scene);
            SceneBuildCount++;
        }
        dc.DrawDrawing(_scene);
        double X(double seconds) => PlotBounds.Left + Math.Clamp(seconds / Math.Max(1, Duration), 0, 1) * PlotBounds.Width;
        dc.DrawLine(new Pen(foreground, 1) { DashStyle = DashStyles.Dash }, new Point(X(CursorSeconds), PlotBounds.Top), new Point(X(CursorSeconds), PlotBounds.Bottom));
        _hover = _hoverPoint is { } hoverAt ? _hits.FindIndex(h => h.Bounds.Contains(hoverAt)) : -1;
        string readout = _hover >= 0 && _hover < _hits.Count ? _hits[_hover] is { Moment: { } hoveredMoment } ? $"{hoveredMoment.Clock} · {hoveredMoment.Title}" + (_hits[_hover].Highlights?.Length > 1 ? $" · {_hits[_hover].Highlights!.Length} highlights; click to cycle" : "") :
            $"{_hits[_hover].Events.Length} event(s) · {ContextAnalysis.Clock(_hits[_hover].Events.Min(e => e.Seconds))}–{ContextAnalysis.Clock(_hits[_hover].Events.Max(e => e.Seconds))} · click to inspect" :
            $"{Events.Length} events · {Moments.Length} highlights · select to inspect";
        var label = Text(readout, foreground); label.MaxTextWidth = Math.Max(50, ActualWidth - 4); label.MaxTextHeight = 16; label.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(label, new Point(2, 204));
        AutomationProperties.SetItemStatus(this, readout);
    }
    private void DrawScene(DrawingContext dc)
    {
        Brush foreground = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string value, Brush brush, int size = 11) => new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var blue = new SolidColorBrush(Color.FromRgb(90, 193, 244)); var red = new SolidColorBrush(Color.FromRgb(242, 165, 133));
        var gold = new SolidColorBrush(Color.FromRgb(244, 202, 105)); var grid = new SolidColorBrush(Color.FromRgb(55, 74, 94));
        void Write(string value, double x, double y, Brush brush, int size = 11)
        {
            var label = Text(value, brush, size); label.MaxTextWidth = Math.Max(10, ActualWidth - x - 4); label.MaxTextHeight = 16;
            label.Trimming = TextTrimming.CharacterEllipsis; dc.DrawText(label, new Point(x, y));
        }
        PlotBounds = new Rect(92, 26, Math.Max(10, ActualWidth - 110), 150);
        double X(double seconds) => PlotBounds.Left + Math.Clamp(seconds / Math.Max(1, Duration), 0, 1) * PlotBounds.Width;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(12, 20, 29)), null, PlotBounds, 5, 5);
        if (RangeStart is { } start && RangeEnd is { } end)
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(32, 244, 202, 105)), null, new Rect(X(start), PlotBounds.Top, Math.Max(2, X(end) - X(start)), PlotBounds.Height));
        int rawStep = Math.Max(1, (int)Math.Ceiling(Duration / 60.0 / Math.Max(2, PlotBounds.Width / 90)));
        int tickStep = new[] { 1, 2, 5, 10, 15, 20, 30, 60 }.FirstOrDefault(n => n >= rawStep, rawStep);
        foreach (int minute in Enumerable.Range(0, Math.Max(1, Duration / 60 / tickStep + 1)).Select(i => i * tickStep))
        {
            double x = X(minute * 60); dc.DrawLine(new Pen(grid, 1), new Point(x, PlotBounds.Top), new Point(x, PlotBounds.Bottom));
            var t = Text(minute + "m", muted); dc.DrawText(t, new Point(Math.Clamp(x - t.Width / 2, PlotBounds.Left, PlotBounds.Right - t.Width), PlotBounds.Bottom + 8));
        }
        for (int row = 0; row < Rows.Length; row++)
        {
            double y = PlotBounds.Top + row * 30 + 15;
            Write(Rows[row], 0, y - 7, row == 0 ? gold : muted);
            dc.DrawLine(new Pen(grid, .5), new Point(PlotBounds.Left, y + 14), new Point(PlotBounds.Right, y + 14));
        }
        int highlightBins = Math.Max(1, (int)(PlotBounds.Width / 16));
        foreach (var group in Moments.Where(m => m.Seconds >= 0 && m.Seconds <= Duration).GroupBy(m => Math.Min(highlightBins - 1, (int)((X(m.Seconds) - PlotBounds.Left) / PlotBounds.Width * highlightBins))))
        {
            var highlights = group.OrderByDescending(m => m.Priority).ToArray();
            var moment = highlights.FirstOrDefault(m => m == SelectedMoment) ?? highlights[0];
            double x = PlotBounds.Left + (group.Key + .5) / highlightBins * PlotBounds.Width, y = PlotBounds.Top + 15;
            var diamond = new StreamGeometry(); using (var c = diamond.Open()) { c.BeginFigure(new Point(x, y - 6), true, true); c.LineTo(new Point(x + 6, y), true, false); c.LineTo(new Point(x, y + 6), true, false); c.LineTo(new Point(x - 6, y), true, false); }
            dc.DrawGeometry(gold, new Pen(foreground, .7), diamond);
            if (highlights.Length > 1) Write(highlights.Length.ToString(), x - 2.5, y - 5, Brushes.Black, 8);
            _hits.Add(new(new Rect(x - 7, y - 9, 14, 18), moment, Array.Empty<ReviewEvent>(), highlights));
        }
        int Row(ReviewEvent e) => e.Category switch { "Combat" => 1, "Objectives" => 2, "Vision" => 3, _ => 4 };
        int eventBins = Math.Max(1, (int)(PlotBounds.Width / 10));
        foreach (var group in Events.Where(e => e.Seconds >= 0 && e.Seconds <= Duration).GroupBy(e => (Row: Row(e), Bin: Math.Min(eventBins - 1, (int)((X(e.Seconds) - PlotBounds.Left) / PlotBounds.Width * eventBins)))))
        {
            var events = group.ToArray(); double x = PlotBounds.Left + (group.Key.Bin + .5) / eventBins * PlotBounds.Width, y = PlotBounds.Top + group.Key.Row * 30 + 15;
            bool personal = events.Any(e => e.Involves(PlayerId) || OpponentId > 0 && e.Involves(OpponentId));
            int team = events.Select(e => e.Team).Where(t => t != 0).Distinct().Count() == 1 ? events.First(e => e.Team != 0).Team : 0;
            Brush color = team == 100 ? blue : team == 200 ? red : muted;
            bool important = events.Any(e => e.Kind is "ELITE_MONSTER_KILL" or "BUILDING_KILL" || e.Kind == "CHAMPION_KILL" && e.Involves(PlayerId));
            double radius = events.Length > 1 ? 5 : 3.5;
            if (!important && events.Length > 1)
            {
                double height = Math.Min(13, 4 + Math.Log2(events.Length) * 2);
                dc.DrawRoundedRectangle(color, null, new Rect(x - 3, y - height / 2, 6, height), 2, 2);
            }
            else dc.DrawEllipse(color, important ? new Pen(gold, 1.5) : personal && group.Key.Row == 1 ? new Pen(foreground, 1) : null, new Point(x, y), radius, radius);
            if (important && events.Length > 1) Write(events.Length > 9 ? "+" : events.Length.ToString(), x - 2.8, y - 6, Brushes.Black, 8);
            _hits.Add(new(new Rect(x - 5, y - 10, 10, 20), null, events));
        }
        _times = Events.Select(e => e.Seconds).Concat(Moments.Select(m => m.Seconds)).Distinct().OrderBy(x => x).ToArray();
        Write("Blue team", 2, 226, blue); Write("Red team", 80, 226, red);
        Write("Shading: analysis interval", 158, 226, muted);
        Write("Gold outline: key event · numbered diamond: grouped highlights", 2, 245, muted);
    }
}
