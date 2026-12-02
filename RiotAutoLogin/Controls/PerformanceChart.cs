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

// Native vector chart. Retains the expensive static scene while cursor/readout
// changes draw only an overlay. Raw samples remain intact for exact inspection.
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
    internal double? HighlightStart { get; set; }
    internal double? HighlightEnd { get; set; }
    internal Rect? HighlightBounds { get; private set; }
    internal bool IntegerAxis { get; set; }
    internal bool CenteredZero { get; set; }
    internal bool IncludeZero { get; set; } = true;
    internal bool Stepped { get; set; }
    internal double[] TickValues { get; set; } = Array.Empty<double>();
    internal Rect ReadoutBounds { get; private set; }
    internal string ReadoutText { get; private set; } = "";
    internal double? FixedMinimum { get; set; }
    internal double? FixedMaximum { get; set; }
    internal event Action<int>? PointSelected;
    internal event Action<int>? CursorChanged;
    internal Rect PlotBounds => _plot;
    internal ChartScale? Scale { get; private set; }
    internal int SelectedIndex { get; private set; } = -1;
    private readonly record struct SceneKey(Size Size, double Dpi, string Culture, Brush Foreground, Brush Muted,
        double[] Values, double[] Average, double[] XValues, ChartMarker[] Markers, double[] Ticks,
        string Unit, string Series, string AverageName, string XLabel, double? Start, double? End,
        bool Integer, bool Centered, bool IncludeZero, bool Stepped, double? Minimum, double? Maximum);
    private SceneKey? _sceneKey;
    private DrawingGroup? _scene;
    private bool _hasPlot;
    internal int SceneBuildCount { get; private set; }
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
        if (SelectedIndex == bounded && _hover == bounded) return;
        SelectPoint(bounded, false);
        _hover = bounded;
        CursorChanged?.Invoke(bounded);
    }
    internal void SelectPoint(int index, bool open)
    {
        int bounded = index >= 0 && index < Values.Length ? index : -1;
        if (SelectedIndex != bounded) { _hover = -1; SelectedIndex = bounded; InvalidateVisual(); }
        if (open && SelectedIndex >= 0) PointSelected?.Invoke(SelectedIndex);
    }
    internal void SelectAtOrBefore(double time)
    {
        int low = 0, high = Values.Length;
        while (low < high) { int middle = (low + high) / 2; if (At(middle) <= time + .000001) low = middle + 1; else high = middle; }
        SelectPoint(low - 1, false);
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
        base.OnRender(dc); DrawTo(dc);
    }
    // Also used by the offline performance harness to compare retained and cold draws.
    internal void DrawTo(DrawingContext dc, bool rebuildScene = false)
    {
        ReadoutText = "";
        if (ActualWidth < 150 || ActualHeight < 120) return;
        Brush foreground = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string text, Brush? brush = null, double size = 11) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush ?? muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var key = new SceneKey(RenderSize, VisualTreeHelper.GetDpi(this).PixelsPerDip, CultureInfo.CurrentCulture.Name, foreground, muted,
            Values, Average, XValues, Markers, TickValues, Unit, SeriesName, AverageName, XLabel, HighlightStart, HighlightEnd,
            IntegerAxis, CenteredZero, IncludeZero, Stepped, FixedMinimum, FixedMaximum);
        if (rebuildScene || _scene == null || key != _sceneKey)
        {
            _scene = new DrawingGroup(); _sceneKey = key; _hasPlot = false; HighlightBounds = null;
            using (var scene = _scene.Open()) DrawScene(scene);
            SceneBuildCount++;
        }
        dc.DrawDrawing(_scene);
        if (!_hasPlot) { AutomationProperties.SetItemStatus(this, ""); return; }
        double X(double value) => _plot.Left + (value - _xMin) / (_xMax - _xMin) * _plot.Width;
        double Y(double value) => _plot.Bottom - (value - Scale!.Minimum) / (Scale.Maximum - Scale.Minimum) * _plot.Height;
        dc.PushClip(new RectangleGeometry(_plot));
        int selected = _hover >= 0 ? _hover : SelectedIndex;
        if (selected >= 0 && selected < Values.Length)
        {
            double x = X(At(selected)); dc.DrawLine(new Pen(foreground, 1) { DashStyle = DashStyles.Dash }, new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            if (double.IsFinite(Values[selected])) dc.DrawEllipse(_primary, new Pen(foreground, 1), new Point(x, Y(Values[selected])), 5, 5);
        }
        dc.Pop();
        // A dedicated footer is outside the axes: inspecting never obscures data.
        ReadoutBounds = new Rect(0, ActualHeight - 42, ActualWidth, 40);
        ReadoutText = "";
        if (selected >= 0 && selected < Values.Length)
        {
            string Value(double value) => double.IsFinite(value) ? value.ToString(Math.Abs(value) >= 100 ? "N0" : "0.##") : "—";
            string label = Labels.Length > selected ? Labels[selected] : "Game " + (selected + 1);
            string values = SeriesName + ": " + Value(Values[selected]);
            if (Average.Length == Values.Length) values += " · " + AverageName + ": " + Value(Average[selected]);
            ReadoutText = label + "\n" + values;
            var caption = Text(label, muted, 10); caption.MaxTextWidth = Math.Max(30, ActualWidth - 4); caption.MaxTextHeight = 14; caption.Trimming = TextTrimming.CharacterEllipsis;
            var exact = Text(values, foreground, 11); exact.MaxTextWidth = Math.Max(30, ActualWidth - 4); exact.MaxTextHeight = 18; exact.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(caption, new Point(2, ReadoutBounds.Top));
            dc.DrawText(exact, new Point(2, ReadoutBounds.Top + 15));
            AutomationProperties.SetItemStatus(this, ReadoutText);
        }
        else AutomationProperties.SetItemStatus(this, "");
    }
    private void DrawScene(DrawingContext dc)
    {
        Brush foreground = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string text, Brush? brush = null, double size = 11) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush ?? muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        void Write(string text, double x, double y, Brush? brush = null, double size = 11) => dc.DrawText(Text(text, brush, size), new Point(x, y));
        Scale = ChartScale.Create(Values.Concat(Average), IncludeZero, FixedMinimum, FixedMaximum);
        if (IntegerAxis)
        {
            double step = Math.Max(1, Math.Ceiling(Scale.Step));
            Scale = new ChartScale(FixedMinimum ?? Math.Floor(Scale.Minimum / step) * step, FixedMaximum ?? Math.Ceiling(Scale.Maximum / step) * step, step);
        }
        if (CenteredZero && Values.Concat(Average).Any(double.IsFinite) && Values.Concat(Average).Where(double.IsFinite).All(v => v == 0)) Scale = new ChartScale(-1, 1, 1);
        double left = Math.Max(58, Scale.Ticks().Max(v => Text(Scale.Label(v)).Width) + 14);
        _plot = new Rect(left, 48, Math.Max(10, ActualWidth - left - 18), ActualHeight - 140);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(12, 20, 29)), null, _plot, 5, 5);
        Write(Unit, 0, 0, foreground, 12);
        double legendX = 0;
        double legendWidth = Math.Max(35, (ActualWidth - 66) / 2);
        void Legend(string label, Brush brush, bool dash)
        {
            dc.DrawLine(new Pen(brush, 2) { DashStyle = dash ? DashStyles.Dash : DashStyles.Solid }, new Point(legendX, 29), new Point(legendX + 21, 29));
            var name = Text(label, foreground); name.MaxTextWidth = legendWidth; name.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(name, new Point(legendX + 27, 21)); legendX += legendWidth + 34;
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
        foreach (double value in TickValues.Length > 0 ? TickValues : Scale.Ticks())
        {
            double y = Y(value);
            dc.DrawLine(new Pen(_grid, 1), new Point(_plot.Left, y), new Point(_plot.Right, y));
            var label = Text(Scale.Label(value)); dc.DrawText(label, new Point(_plot.Left - label.Width - 9, y - label.Height / 2));
            double half = value + Scale.Step / 2;
            if (TickValues.Length == 0 && half < Scale.Maximum && (!IntegerAxis || half == Math.Round(half))) dc.DrawLine(new Pen(_minor, 1) { DashStyle = DashStyles.Dot }, new Point(_plot.Left, Y(half)), new Point(_plot.Right, Y(half)));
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
        if (HighlightStart is { } start && HighlightEnd is { } end && end >= _xMin && start <= _xMax)
        {
            HighlightBounds = new Rect(X(Math.Clamp(start, _xMin, _xMax)), _plot.Top,
                Math.Max(1, X(Math.Clamp(end, _xMin, _xMax)) - X(Math.Clamp(start, _xMin, _xMax))), _plot.Height);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(26, 244, 202, 105)), null, HighlightBounds.Value);
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(145, 244, 202, 105)), 1) { DashStyle = DashStyles.Dash };
            dc.DrawLine(edge, HighlightBounds.Value.TopLeft, HighlightBounds.Value.BottomLeft);
            dc.DrawLine(edge, HighlightBounds.Value.TopRight, HighlightBounds.Value.BottomRight);
        }
        void Series(double[] values, Brush color, bool dash)
        {
            var geometry = new StreamGeometry(); bool started = false; Point previous = new();
            using (var context = geometry.Open())
                for (int i = 0; i < values.Length; i++)
                {
                    if (!double.IsFinite(values[i])) { started = false; continue; }
                    var point = new Point(X(At(i)), Y(values[i]));
                    if (!started) { context.BeginFigure(point, false, false); started = true; }
                    else { if (Stepped) context.LineTo(new Point(point.X, previous.Y), true, false); context.LineTo(point, true, false); }
                    previous = point;
                }
            geometry.Freeze(); dc.DrawGeometry(null, new Pen(color, 2) { DashStyle = dash ? DashStyles.Dash : DashStyles.Solid }, geometry);
            if (values.Length <= Math.Min(160, _plot.Width / 7)) for (int i = 0; i < values.Length; i++)
                if (double.IsFinite(values[i])) dc.DrawEllipse(color, null, new Point(X(At(i)), Y(values[i])), 3, 3);
        }
        Series(Values, _primary, false);
        if (Average.Length == Values.Length) Series(Average, _secondary, true);
        foreach (var marker in Markers.Where(m => m.X >= _xMin && m.X <= _xMax).Take(100))
            dc.DrawLine(new Pen(_secondary, 1) { DashStyle = DashStyles.Dot }, new Point(X(marker.X), _plot.Top), new Point(X(marker.X), _plot.Top + 7));
        dc.Pop();
        var title = Text(XLabel, muted, 10); title.MaxTextWidth = Math.Max(40, _plot.Width); title.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(title, new Point(_plot.Left + Math.Max(0, (_plot.Width - title.Width) / 2), _plot.Bottom + 28));
        _hasPlot = true;
    }
}
