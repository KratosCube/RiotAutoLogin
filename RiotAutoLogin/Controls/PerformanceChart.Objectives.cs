using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

internal sealed partial class PerformanceChart
{
    private sealed record ObjectiveHit(Rect Bounds, ChartMarker[] Events);
    private readonly List<ObjectiveHit> _objectiveHits = new();
    private int _objectiveHover = -1;
    private Point? _objectiveHoverPoint;
    internal Rect[] ObjectiveBounds => _objectiveHits.Select(h => h.Bounds).ToArray();
    internal int ObjectiveEventCount => _objectiveHits.Sum(h => h.Events.Length);
    internal bool InspectObjectiveAt(Point point)
    {
        _objectiveHoverPoint = point;
        int next = _objectiveHits.FindIndex(h => h.Bounds.Contains(point));
        if (next != _objectiveHover) { _objectiveHover = next; InvalidateVisual(); }
        return next >= 0;
    }
    private void ClearObjectiveHover() { _objectiveHoverPoint = null; if (_objectiveHover >= 0) { _objectiveHover = -1; InvalidateVisual(); } }
    private bool ChooseObjectiveAt(Point point)
    {
        var hit = _objectiveHits.FirstOrDefault(h => h.Bounds.Contains(point));
        if (hit == null) return false;
        double time = _xMin + (point.X - _plot.Left) / _plot.Width * (_xMax - _xMin);
        var marker = hit.Events.OrderBy(m => Math.Abs(m.X - time)).First();
        ObjectiveSelected?.Invoke(marker); return true;
    }
    private void DrawObjectives(DrawingContext dc, Func<double, double> x, Brush foreground, Brush muted)
    {
        if (Markers.Length == 0) return;
        var label = new FormattedText("Events", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(label, new Point(0, 43));
        double y = 50;
        dc.DrawLine(new Pen(muted, .4), new Point(_plot.Left, y), new Point(_plot.Right, y));
        // All events survive grouping. No arbitrary first-100 truncation, and no
        // overlapping icon controls or tooltip panels over the data.
        foreach (var group in Markers.Where(m => m.X >= _xMin && m.X <= _xMax).GroupBy(m => (int)((x(m.X) - _plot.Left) / 10)))
        {
            var events = group.OrderBy(m => m.X).ToArray();
            double center = Math.Clamp(events.Average(m => x(m.X)), _plot.Left + 4, _plot.Right - 4);
            int team = events.Select(m => m.Team).Distinct().Count() == 1 ? events[0].Team : 0;
            Brush color = team == 100 ? _primary : team == 200 ? _secondary : muted;
            var outline = new Pen(foreground, .7);
            if (events.Any(m => m.Kind == "ELITE_MONSTER_KILL"))
            {
                var diamond = new StreamGeometry(); using (var path = diamond.Open())
                { path.BeginFigure(new Point(center, y - 4), true, true); path.LineTo(new Point(center + 4, y), true, false); path.LineTo(new Point(center, y + 4), true, false); path.LineTo(new Point(center - 4, y), true, false); }
                diamond.Freeze(); dc.DrawGeometry(color, outline, diamond);
            }
            else dc.DrawRectangle(color, outline, new Rect(center - 3.5, y - 3.5, 7, 7));
            if (events.Length > 1) dc.DrawLine(new Pen(foreground, 1), new Point(center - 3, y + 6), new Point(center + 3, y + 6));
            _objectiveHits.Add(new(new Rect(center - 5, y - 7, 10, 15), events));
        }
    }
}
