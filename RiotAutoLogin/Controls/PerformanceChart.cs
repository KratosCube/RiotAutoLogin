using RiotAutoLogin.Models;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

internal sealed record ChartMarker(double X, string Label);

// Native vector chart. Keeps raw data for hit testing and uses a single retained
// path per series. Missing values break lines rather than invent observations.
internal sealed class PerformanceChart : FrameworkElement
{
    internal double[] Values { get; set; } = Array.Empty<double>();
    internal double[] Average { get; set; } = Array.Empty<double>();
    internal string Unit { get; set; } = "";
    internal string SeriesName { get; set; } = "Game";
    internal string AverageName { get; set; } = "Trailing 5-game mean";
    internal string XLabel { get; set; } = "Game number · oldest → newest";
    internal double[] XValues { get; set; } = Array.Empty<double>();
    internal string[] Labels { get; set; } = Array.Empty<string>();
    internal ChartMarker[] Markers { get; set; } = Array.Empty<ChartMarker>();
    internal bool IncludeZero { get; set; } = true;
    internal double? FixedMinimum { get; set; }
    internal double? FixedMaximum { get; set; }
    internal event Action<int>? PointSelected;
    internal event Action<int>? CursorChanged;
    internal Rect PlotBounds => _plot;
    internal ChartScale? Scale { get; private set; }
    internal int SelectedIndex { get; private set; } = -1;
    private Rect _plot;
    private double _xMin, _xMax;
    private int _hover = -1;
    private readonly Brush _primary = new SolidColorBrush(Color.FromRgb(90, 193, 244));
    private readonly Brush _secondary = new SolidColorBrush(Color.FromRgb(242, 165, 133));
    private readonly Brush _grid = new SolidColorBrush(Color.FromRgb(55, 74, 94));
    private readonly Brush _minor = new SolidColorBrush(Color.FromRgb(32, 47, 64));
    internal PerformanceChart()
    {
        Height = 282; MinWidth = 240; Focusable = true; ClipToBounds = true;
        AutomationProperties.SetName(this, "Interactive performance chart");
        AutomationProperties.SetHelpText(this, "Move over a point for exact values. Use Left and Right keys; Enter opens a game when available.");
        MouseMove += (_, e) => { var p = e.GetPosition(this); int index = _plot.Contains(p) ? Nearest(p.X) : -1; if (_hover != index) InspectPoint(index); };
        MouseLeave += (_, _) => InspectPoint(-1);
        MouseLeftButtonDown += (_, e) => { if (!_plot.Contains(e.GetPosition(this))) return; Focus(); SelectPoint(Nearest(e.GetPosition(this).X), true); e.Handled = true; };
        KeyDown += (_, e) =>
        {
            if (Values.Length == 0) return;
            if (e.Key is Key.Left or Key.Right or Key.Home or Key.End)
            {
                int next = e.Key == Key.Home ? 0 : e.Key == Key.End ? Values.Length - 1 : Math.Clamp((SelectedIndex < 0 ? 0 : SelectedIndex) + (e.Key == Key.Left ? -1 : 1), 0, Values.Length - 1);
                InspectPoint(next); e.Handled = true;
            }
            else if (e.Key == Key.Enter && SelectedIndex >= 0) { PointSelected?.Invoke(SelectedIndex); e.Handled = true; }
        };
    }
    internal void InspectPoint(int index)
    {
        int bounded = index >= 0 && index < Values.Length ? index : -1;
        SelectPoint(bounded, false);
        _hover = bounded;
        CursorChanged?.Invoke(bounded);
    }
    internal void SelectPoint(int index, bool open)
    {
        int bounded = index >= 0 && index < Values.Length ? index : -1;
        if (SelectedIndex != bounded) _hover = -1;
        SelectedIndex = bounded;
        InvalidateVisual();
        if (open && SelectedIndex >= 0) PointSelected?.Invoke(SelectedIndex);
    }
    private double At(int i) => XValues.Length == Values.Length ? XValues[i] : i + 1;
    private int Nearest(double x)
    {
        if (Values.Length == 0 || _plot.Width <= 0) return -1;
        double value = _xMin + (x - _plot.Left) / _plot.Width * (_xMax - _xMin);
        int low = 0, high = Values.Length - 1;
        while (low < high) { int middle = (low + high) / 2; if (At(middle) < value) low = middle + 1; else high = middle; }
        return low > 0 && Math.Abs(At(low - 1) - value) < Math.Abs(At(low) - value) ? low - 1 : low;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth < 150 || ActualHeight < 120) return;
        Brush foreground = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string text, Brush? brush = null, double size = 11) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush ?? muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        void Write(string text, double x, double y, Brush? brush = null, double size = 11) => dc.DrawText(Text(text, brush, size), new Point(x, y));
        Scale = ChartScale.Create(Values.Concat(Average), IncludeZero, FixedMinimum, FixedMaximum);
        double left = Math.Max(58, Scale.Ticks().Max(v => Text(Scale.Label(v)).Width) + 14);
        _plot = new Rect(left, 48, Math.Max(10, ActualWidth - left - 18), ActualHeight - 100);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(12, 20, 29)), null, _plot, 5, 5);
        Write(Unit, 0, 0, foreground, 12);
        double legendX = left;
        void Legend(string label, Brush brush, bool dash)
        {
            dc.DrawLine(new Pen(brush, 2) { DashStyle = dash ? DashStyles.Dash : DashStyles.Solid }, new Point(legendX, 29), new Point(legendX + 21, 29));
            Write(label, legendX + 27, 21, foreground); legendX += Text(label).Width + 46;
        }
        Legend(SeriesName, _primary, false);
        if (Average.Length == Values.Length && Average.Length > 0) Legend(AverageName, _secondary, true);
        if (Values.Length == 0 || !Values.Concat(Average).Any(double.IsFinite))
        {
            var empty = Text(Values.Length == 0 ? "No saved data" : "No recorded values for this comparison");
            empty.MaxTextWidth = Math.Max(40, _plot.Width - 16); dc.DrawText(empty, new Point(left + 8, 75)); return;
        }
        _xMin = At(0); _xMax = At(Values.Length - 1);
        if (!double.IsFinite(_xMin) || !double.IsFinite(_xMax)) return;
        if (_xMax <= _xMin) { _xMin -= .5; _xMax += .5; }
        double X(double value) => _plot.Left + (value - _xMin) / (_xMax - _xMin) * _plot.Width;
        double Y(double value) => _plot.Bottom - (value - Scale.Minimum) / (Scale.Maximum - Scale.Minimum) * _plot.Height;
        foreach (double value in Scale.Ticks())
        {
            double y = Y(value);
            dc.DrawLine(new Pen(_grid, 1), new Point(_plot.Left, y), new Point(_plot.Right, y));
            var label = Text(Scale.Label(value)); dc.DrawText(label, new Point(_plot.Left - label.Width - 9, y - label.Height / 2));
            double half = value + Scale.Step / 2;
            if (half < Scale.Maximum) dc.DrawLine(new Pen(_minor, 1) { DashStyle = DashStyles.Dot }, new Point(_plot.Left, Y(half)), new Point(_plot.Right, Y(half)));
        }
        int tickCount = Math.Max(3, Math.Min(7, (int)_plot.Width / 55 + 1));
        var ticks = XValues.Length == Values.Length ? ChartScale.Create(new[] { _xMin, _xMax }, false).Ticks().Where(t => t >= _xMin && t <= _xMax)
            : Enumerable.Range(0, Math.Min(Values.Length, tickCount)).Select(i => Values.Length == 1 ? 1 : 1 + Math.Round((Values.Length - 1.0) * i / (Math.Min(Values.Length, tickCount) - 1))).Distinct();
        foreach (double value in ticks)
        {
            double x = X(value); dc.DrawLine(new Pen(_grid, 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            var label = Text(value.ToString(XValues.Length == Values.Length ? "0.#" : "0")); dc.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, _plot.Left, _plot.Right - label.Width), _plot.Bottom + 9));
        }
        dc.DrawLine(new Pen(_grid, 1.5), _plot.BottomLeft, _plot.BottomRight);
        dc.DrawLine(new Pen(_grid, 1.5), _plot.TopLeft, _plot.BottomLeft);
        if (Scale.Minimum < 0 && Scale.Maximum > 0) dc.DrawLine(new Pen(muted, 1.5), new Point(_plot.Left, Y(0)), new Point(_plot.Right, Y(0)));
        dc.PushClip(new RectangleGeometry(_plot));
        void Series(double[] values, Brush color, bool dash)
        {
            var geometry = new StreamGeometry(); bool started = false;
            using (var context = geometry.Open())
                for (int i = 0; i < values.Length; i++)
                {
                    if (!double.IsFinite(values[i])) { started = false; continue; }
                    var point = new Point(X(At(i)), Y(values[i]));
                    if (!started) { context.BeginFigure(point, false, false); started = true; } else context.LineTo(point, true, false);
                }
            geometry.Freeze(); dc.DrawGeometry(null, new Pen(color, 2) { DashStyle = dash ? DashStyles.Dash : DashStyles.Solid }, geometry);
            if (values.Length <= Math.Min(160, _plot.Width / 7)) for (int i = 0; i < values.Length; i++)
                if (double.IsFinite(values[i])) dc.DrawEllipse(color, null, new Point(X(At(i)), Y(values[i])), 3, 3);
        }
        Series(Values, _primary, false);
        if (Average.Length == Values.Length) Series(Average, _secondary, true);
        foreach (var marker in Markers.Where(m => m.X >= _xMin && m.X <= _xMax).Take(100))
            dc.DrawLine(new Pen(_secondary, 1) { DashStyle = DashStyles.Dot }, new Point(X(marker.X), _plot.Top), new Point(X(marker.X), _plot.Bottom));
        int selected = _hover >= 0 ? _hover : SelectedIndex;
        if (selected >= 0 && selected < Values.Length)
        {
            double x = X(At(selected)); dc.DrawLine(new Pen(foreground, 1) { DashStyle = DashStyles.Dash }, new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            if (double.IsFinite(Values[selected])) dc.DrawEllipse(_primary, new Pen(foreground, 1), new Point(x, Y(Values[selected])), 5, 5);
        }
        dc.Pop();
        if (selected >= 0 && selected < Values.Length)
        {
            string Value(double value) => double.IsFinite(value) ? value.ToString("N2") : "unavailable";
            string line = (Labels.Length > selected ? Labels[selected] : "Game " + (selected + 1)) + "\n" + SeriesName + ": " + Value(Values[selected]) + " " + Unit;
            if (Average.Length == Values.Length) line += " · " + AverageName + ": " + Value(Average[selected]);
            var nearby = Markers.Where(m => Math.Abs(m.X - At(selected)) <= .6).Take(3).Select(m => m.Label).ToArray();
            if (nearby.Length > 0) line += "\n" + string.Join(" · ", nearby);
            var text = Text(line, foreground); text.MaxTextWidth = Math.Max(50, _plot.Width - 22); text.Trimming = TextTrimming.CharacterEllipsis;
            if (_hover >= 0 || IsKeyboardFocusWithin)
            {
                var box = new Rect(_plot.Left + 6, _plot.Top + 6, Math.Min(text.Width + 16, _plot.Width - 12), text.Height + 12);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(245, 24, 37, 51)), new Pen(_grid, 1), box, 5, 5);
                dc.DrawText(text, new Point(box.Left + 8, box.Top + 6));
            }
            else
            {
                // Linked panels show the exact value without covering their curves.
                var value = Text(Value(Values[selected]), _primary);
                dc.DrawText(value, new Point(ActualWidth - value.Width - 8, 1));
            }
            AutomationProperties.SetItemStatus(this, line);
        }
        var title = Text(XLabel, foreground); dc.DrawText(title, new Point(_plot.Left + Math.Max(0, (_plot.Width - title.Width) / 2), ActualHeight - 19));
    }
}
