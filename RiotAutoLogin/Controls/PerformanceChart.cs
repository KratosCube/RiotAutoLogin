using RiotAutoLogin.Models;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

internal enum PerformanceChartKind { Line, Points, Results, Lead }

internal sealed record ChartMarker(double X, string Label, string Kind = "ELITE_MONSTER_KILL", int Team = 0);

// Native vector chart. Retains the expensive static scene while cursor/readout
// changes draw only an overlay. Raw samples remain intact for exact inspection.
internal sealed partial class PerformanceChart : FrameworkElement
{
    private readonly DrawingViewport _viewport;
    internal string PrimaryChampion { get; set; } = "";
    internal string SecondaryChampion { get; set; } = "";
    internal ImageSource? PrimaryPortrait { get; set; }
    internal ImageSource? SecondaryPortrait { get; set; }
    internal PerformanceChartKind Kind { get; set; }
    internal string PositiveName { get; set; } = "Player ahead";
    internal string NegativeName { get; set; } = "Opponent ahead";
    internal Rect ResultStripBounds { get; private set; }
    internal int ResultBucketCount { get; private set; }
    internal int RangeColumnCount { get; private set; }
    internal int PositiveAreaSegments { get; private set; }
    internal int NegativeAreaSegments { get; private set; }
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
    internal event Action<ChartMarker>? ObjectiveSelected;
    internal Rect PlotBounds => _plot;
    internal ChartScale? Scale { get; private set; }
    internal int SelectedIndex { get; private set; } = -1;
    private readonly record struct SceneKey(Size Size, double Dpi, string Culture, Brush Foreground, Brush Muted,
        double[] Values, double[] Average, double[] XValues, ChartMarker[] Markers, double[] Ticks,
        string Unit, string Series, string AverageName, string XLabel, double? Start, double? End,
        bool Integer, bool Centered, bool IncludeZero, bool Stepped, double? Minimum, double? Maximum, PerformanceChartKind Kind, string Positive, string Negative, string PrimaryChampion, string SecondaryChampion, ImageSource? PrimaryPortrait, ImageSource? SecondaryPortrait);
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
        _viewport = new DrawingViewport(this);
        Height = 282; MinWidth = 240; Focusable = true; ClipToBounds = true;
        AutomationProperties.SetName(this, "Interactive performance chart");
        AutomationProperties.SetHelpText(this, "Move over a point for exact values. Use Left and Right keys; Enter opens a game when available.");
        void LeaveHover() { if (_hover >= 0) { _hover = -1; InvalidateVisual(); } }
        // Retain the last inspected observation across scrolling and mouse leave.
        MouseMove += (_, e) => { var p = e.GetPosition(this); if (InspectObjectiveAt(p)) { LeaveHover(); return; } if (ContainsSample(p)) { int index = Nearest(p.X); if (_hover != index) InspectPoint(index); } else LeaveHover(); };
        MouseLeave += (_, _) => { ClearObjectiveHover(); LeaveHover(); };
        MouseLeftButtonDown += (_, e) => { if (ChooseAt(e.GetPosition(this))) e.Handled = true; };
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
    private bool ContainsSample(Point point) => _plot.Contains(point) || Kind == PerformanceChartKind.Results && ResultStripBounds.Contains(point);
    internal bool ChooseAt(Point point)
    {
        if (ChooseObjectiveAt(point)) return true;
        if (!ContainsSample(point) || Values.Length == 0) return false;
        Focus(); SelectPoint(Nearest(point.X), true); return true;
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
        base.OnRender(dc); if (_scene == null || _viewport.CanDraw()) DrawTo(dc);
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
            IntegerAxis, CenteredZero, IncludeZero, Stepped, FixedMinimum, FixedMaximum, Kind, PositiveName, NegativeName, PrimaryChampion, SecondaryChampion, PrimaryPortrait, SecondaryPortrait);
        if (rebuildScene || _scene == null || key != _sceneKey)
        {
            _scene = new DrawingGroup(); _sceneKey = key; _hasPlot = false; HighlightBounds = null; ResultStripBounds = Rect.Empty; ResultBucketCount = RangeColumnCount = PositiveAreaSegments = NegativeAreaSegments = 0;
            _objectiveHits.Clear();
            using (var scene = _scene.Open()) DrawScene(scene);
            SceneBuildCount++;
        }
        dc.DrawDrawing(_scene);
        _objectiveHover = _objectiveHoverPoint is { } objectivePoint ? _objectiveHits.FindIndex(h => h.Bounds.Contains(objectivePoint)) : -1;
        if (!_hasPlot) { AutomationProperties.SetItemStatus(this, ""); return; }
        double X(double value) => _plot.Left + (value - _xMin) / (_xMax - _xMin) * _plot.Width;
        double Y(double value) => _plot.Bottom - (value - Scale!.Minimum) / (Scale.Maximum - Scale.Minimum) * _plot.Height;
        dc.PushClip(new RectangleGeometry(_plot));
        int selected = _hover >= 0 ? _hover : SelectedIndex;
        if (selected >= 0 && selected < Values.Length)
        {
            double x = X(At(selected)); dc.DrawLine(new Pen(foreground, 1) { DashStyle = DashStyles.Dash }, new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            double inspected = Kind == PerformanceChartKind.Results ? (Average.Length == Values.Length ? Average[selected] : double.NaN) : Values[selected];
            if (double.IsFinite(inspected)) dc.DrawEllipse(Kind == PerformanceChartKind.Lead && inspected < 0 ? _secondary : _primary, new Pen(foreground, 1), new Point(x, Y(inspected)), 5, 5);
        }
        dc.Pop();
        if (Kind == PerformanceChartKind.Results && selected >= 0 && selected < Values.Length)
        {
            double x = X(At(selected));
            dc.DrawRectangle(null, new Pen(foreground, 1), new Rect(Math.Clamp(x - 3, ResultStripBounds.Left, Math.Max(ResultStripBounds.Left, ResultStripBounds.Right - 6)), ResultStripBounds.Top - 1, 6, ResultStripBounds.Height + 2));
        }
        // A dedicated footer is outside the axes: inspecting never obscures data.
        ReadoutBounds = new Rect(0, ActualHeight - 42, ActualWidth, 40);
        ReadoutText = "";
        if (_objectiveHover >= 0 && _objectiveHover < _objectiveHits.Count)
        {
            var group = _objectiveHits[_objectiveHover].Events;
            string caption = group.Length == 1 ? "Objective event · select to inspect" : $"{group.Length} objective events · select to inspect";
            string detail = string.Join(" · ", group.Take(2).Select(m => m.Label)) + (group.Length > 2 ? $" · +{group.Length - 2} more" : "");
            ReadoutText = caption + "\n" + detail;
            var first = Text(caption); first.MaxTextWidth = Math.Max(30, ActualWidth - 4); first.MaxTextHeight = 16; first.Trimming = TextTrimming.CharacterEllipsis;
            var second = Text(detail, foreground); second.MaxTextWidth = Math.Max(30, ActualWidth - 4); second.MaxTextHeight = 18; second.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(first, new Point(2, ReadoutBounds.Top)); dc.DrawText(second, new Point(2, ReadoutBounds.Top + 18));
            AutomationProperties.SetItemStatus(this, ReadoutText);
        }
        else if (selected >= 0 && selected < Values.Length)
        {
            string Value(double value) => double.IsFinite(value) ? (Kind == PerformanceChartKind.Lead && value > 0 ? "+" : "") + value.ToString(Math.Abs(value) >= 100 ? "N0" : "0.##") : "—";
            string label = Labels.Length > selected ? Labels[selected] : "Game " + (selected + 1);
            string values = SeriesName + ": " + Value(Values[selected]);
            if (Average.Length == Values.Length) values += " · " + AverageName + ": " + Value(Average[selected]);
            if (Kind == PerformanceChartKind.Results)
            {
                int wins = 0, losses = 0;
                for (int i = Math.Max(0, selected - 4); i <= selected; i++) { if (Values[i] == 100) wins++; else if (Values[i] == 0) losses++; }
                string outcome = Values[selected] == 100 ? "WIN" : Values[selected] == 0 ? "LOSS" : "—";
                values = wins + losses == 0 ? "Result: " + outcome : $"{outcome} · {wins}/{wins + losses} wins · {wins * 100.0 / (wins + losses):0.#}%";
            }
            ReadoutText = label + "\n" + values;
            var caption = Text(label, muted, 11); caption.MaxTextWidth = Math.Max(30, ActualWidth - 4); caption.MaxTextHeight = 16; caption.Trimming = TextTrimming.CharacterEllipsis;
            var exact = Text(values, foreground, 11); exact.MaxTextWidth = Math.Max(30, ActualWidth - 4); exact.MaxTextHeight = 18; exact.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(caption, new Point(2, ReadoutBounds.Top));
            dc.DrawText(exact, new Point(2, ReadoutBounds.Top + 18));
            AutomationProperties.SetItemStatus(this, ReadoutText);
        }
        else
        {
            string hint = Kind == PerformanceChartKind.Results ? (ResultBucketCount < Values.Length ? $"{Values.Length} games · cells group nearby games" : "Each cell = one game · W win / L loss") :
                Kind == PerformanceChartKind.Points && RangeColumnCount > 0 ? $"{Values.Length} games · columns show min–max" : Markers.Length > 0 ? "◆ Monsters   ■ Buildings · hover or select" : "";
            if (hint.Length > 0)
            {
                var caption = Text(hint, muted, 11); caption.MaxTextWidth = Math.Max(30, ActualWidth - 4); caption.MaxTextHeight = 16; caption.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(caption, new Point(2, ReadoutBounds.Top));
            }
            AutomationProperties.SetItemStatus(this, hint);
        }
    }
    private void DrawScene(DrawingContext dc)
    {
        Brush foreground = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string text, Brush? brush = null, double size = 11) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush ?? muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        void Write(string text, double x, double y, Brush? brush = null, double size = 11) => dc.DrawText(Text(text, brush, size), new Point(x, y));
        Scale = ChartScale.Create(Values.Concat(Average), IncludeZero, FixedMinimum, FixedMaximum);
        if (Kind == PerformanceChartKind.Lead && CenteredZero && !FixedMinimum.HasValue && !FixedMaximum.HasValue)
        {
            double extent = Values.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max();
            Scale = extent == 0 ? new ChartScale(-1, 1, 1) : ChartScale.Create(new[] { -extent, extent }, false);
        }
        if (IntegerAxis)
        {
            double step = Math.Max(1, Math.Ceiling(Scale.Step));
            Scale = new ChartScale(FixedMinimum ?? Math.Floor(Scale.Minimum / step) * step, FixedMaximum ?? Math.Ceiling(Scale.Maximum / step) * step, step);
        }
        if (CenteredZero && Values.Concat(Average).Any(double.IsFinite) && Values.Concat(Average).Where(double.IsFinite).All(v => v == 0)) Scale = new ChartScale(-1, 1, 1);
        string AxisLabel(double value) => (Kind == PerformanceChartKind.Lead && value > 0 ? "+" : "") + Scale.Label(value);
        double left = Math.Max(58, Scale.Ticks().Max(v => Text(AxisLabel(v)).Width) + 14);
        double objectiveSpace = Markers.Length > 0 ? 16 : 0;
        _plot = new Rect(left, 48 + objectiveSpace, Math.Max(10, ActualWidth - left - 18), Math.Max(10, ActualHeight - 140 - objectiveSpace - (Kind == PerformanceChartKind.Results ? 18 : 0)));
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(12, 20, 29)), null, _plot, 5, 5);
        Write(Unit, 0, 0, foreground, 12);
        double legendX = 0;
        bool portraits = PrimaryChampion.Length > 0 || SecondaryChampion.Length > 0;
        double legendWidth = Math.Max(28, (ActualWidth - (portraits ? 108 : 66)) / 2);
        void Legend(string label, Brush brush, bool dash, bool point = false, ImageSource? image = null, string champion = "")
        {
            double origin = legendX;
            if (portraits)
            {
                var icon = new Rect(legendX, 18, 20, 20);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(28, 43, 58)), null, icon, 4, 4);
                if (image != null) { dc.PushClip(new RectangleGeometry(icon, 4, 4)); dc.DrawImage(image, icon); dc.Pop(); }
                else Write(champion.Length > 0 ? champion[..1].ToUpperInvariant() : "—", legendX + 6, 21, muted, 9);
                legendX += 24;
            }
            if (point) dc.DrawEllipse(brush, null, new Point(legendX + 10, 29), 3, 3);
            else dc.DrawLine(new Pen(brush, 2) { DashStyle = dash ? DashStyles.Dash : DashStyles.Solid }, new Point(legendX, 29), new Point(legendX + 21, 29));
            var name = Text(label, foreground); name.MaxTextWidth = legendWidth; name.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(name, new Point(legendX + 27, 21)); legendX = origin + legendWidth + (portraits ? 54 : 34);
        }
        if (Kind == PerformanceChartKind.Results)
        {
            Legend("Win % (5)", _primary, false);
            dc.DrawRectangle(_primary, null, new Rect(legendX, 24, 9, 9)); Write("W", legendX + 13, 21, foreground);
            dc.DrawRectangle(_secondary, null, new Rect(legendX + 36, 24, 9, 9)); Write("L", legendX + 49, 21, foreground);
        }
        else if (Kind == PerformanceChartKind.Lead) { Legend(PositiveName, _primary, false, false, PrimaryPortrait, PrimaryChampion); Legend(NegativeName, _secondary, false, false, SecondaryPortrait, SecondaryChampion); }
        else { Legend(SeriesName, _primary, false, Kind == PerformanceChartKind.Points, PrimaryPortrait, PrimaryChampion); if (Average.Length == Values.Length && Average.Length > 0) Legend(AverageName, _secondary, true, false, SecondaryPortrait, SecondaryChampion); }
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
        foreach (double value in Kind == PerformanceChartKind.Results ? new[] { 0.0, 50.0, 100.0 } : TickValues.Length > 0 ? TickValues : Scale.Ticks())
        {
            double y = Y(value);
            dc.DrawLine(new Pen(_grid, 1), new Point(_plot.Left, y), new Point(_plot.Right, y));
            var label = Text(AxisLabel(value)); dc.DrawText(label, new Point(_plot.Left - label.Width - 9, y - label.Height / 2));
            double half = value + Scale.Step / 2;
            if (Kind != PerformanceChartKind.Results && TickValues.Length == 0 && half < Scale.Maximum && (!IntegerAxis || half == Math.Round(half))) dc.DrawLine(new Pen(_minor, 1) { DashStyle = DashStyles.Dot }, new Point(_plot.Left, Y(half)), new Point(_plot.Right, Y(half)));
        }
        int tickCount = Math.Max(3, Math.Min(7, (int)_plot.Width / 55 + 1));
        var ticks = XValues.Length == Values.Length ? ChartScale.Create(new[] { _xMin, _xMax }, false).Ticks().Where(t => t >= _xMin && t <= _xMax)
            : Enumerable.Range(0, Math.Min(Values.Length, tickCount)).Select(i => Values.Length == 1 ? 1 : 1 + Math.Round((Values.Length - 1.0) * i / (Math.Min(Values.Length, tickCount) - 1))).Distinct();
        foreach (double value in ticks)
        {
            double x = X(value); dc.DrawLine(new Pen(_grid, 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            var label = Text(value.ToString(XValues.Length == Values.Length ? "0.#" : "0")); dc.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, _plot.Left, _plot.Right - label.Width), _plot.Bottom + (Kind == PerformanceChartKind.Results ? 27 : 9)));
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
        void Series(double[] values, Brush color, bool dash, bool markers = true)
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
            if (markers && values.Length <= Math.Min(160, _plot.Width / 7)) for (int i = 0; i < values.Length; i++)
                if (double.IsFinite(values[i])) dc.DrawEllipse(color, null, new Point(X(At(i)), Y(values[i])), 3, 3);
        }
        if (Kind == PerformanceChartKind.Points) { DrawPoints(dc, X, Y); if (Average.Length == Values.Length) Series(Average, _secondary, true, false); }
        else if (Kind == PerformanceChartKind.Results) { if (Average.Length == Values.Length) Series(Average, _primary, false, Values.Length == 1); }
        else if (Kind == PerformanceChartKind.Lead)
        {
            DrawLead(dc, X, Y);
            dc.DrawLine(new Pen(muted, 1.5), new Point(_plot.Left, Y(0)), new Point(_plot.Right, Y(0)));
        }
        else { Series(Values, _primary, false); if (Average.Length == Values.Length) Series(Average, _secondary, true); }
        dc.Pop();
        DrawObjectives(dc, X, foreground, muted);
        if (Kind == PerformanceChartKind.Results) DrawResults(dc, X);
        var title = Text(XLabel, muted, 10); title.MaxTextWidth = Math.Max(40, _plot.Width); title.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(title, new Point(_plot.Left + Math.Max(0, (_plot.Width - title.Width) / 2), _plot.Bottom + (Kind == PerformanceChartKind.Results ? 46 : 28)));
        _hasPlot = true;
    }

    private static void Dot(StreamGeometryContext context, double x, double y, double radius)
    {
        context.BeginFigure(new Point(x - radius, y), true, true);
        context.ArcTo(new Point(x + radius, y), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
        context.ArcTo(new Point(x - radius, y), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
    }
    private static void Rectangle(StreamGeometryContext context, Rect rectangle)
    {
        context.BeginFigure(rectangle.TopLeft, true, true);
        context.LineTo(rectangle.TopRight, true, false); context.LineTo(rectangle.BottomRight, true, false); context.LineTo(rectangle.BottomLeft, true, false);
    }
    private void DrawPoints(DrawingContext dc, Func<double, double> x, Func<double, double> y)
    {
        var brush = new SolidColorBrush(Color.FromArgb(155, 90, 193, 244));
        var dots = new StreamGeometry { FillRule = FillRule.Nonzero }; var ranges = new StreamGeometry();
        using (var points = dots.Open()) using (var spans = ranges.Open())
        {
            if (Values.Length <= _plot.Width * 2)
            {
                for (int i = 0; i < Values.Length; i++) if (double.IsFinite(Values[i])) Dot(points, x(At(i)), y(Values[i]), 2.5);
            }
            else
            {
                // Dense columns retain observed extrema. Batch them into one path rather than thousands of drawing objects.
                int columns = Math.Max(1, (int)_plot.Width);
                var low = Enumerable.Repeat(double.PositiveInfinity, columns).ToArray();
                var high = Enumerable.Repeat(double.NegativeInfinity, columns).ToArray();
                for (int i = 0; i < Values.Length; i++) if (double.IsFinite(Values[i]))
                {
                    int column = Math.Clamp((int)(x(At(i)) - _plot.Left), 0, columns - 1);
                    low[column] = Math.Min(low[column], Values[i]); high[column] = Math.Max(high[column], Values[i]);
                }
                for (int i = 0; i < columns; i++) if (double.IsFinite(low[i]))
                {
                    double px = _plot.Left + i + .5; RangeColumnCount++;
                    if (low[i] == high[i]) Dot(points, px, y(low[i]), 1.5);
                    else { spans.BeginFigure(new Point(px, y(high[i])), false, false); spans.LineTo(new Point(px, y(low[i])), true, false); }
                }
            }
        }
        dots.Freeze(); ranges.Freeze();
        dc.DrawGeometry(brush, null, dots); dc.DrawGeometry(null, new Pen(brush, 1.5), ranges);
    }
    private void DrawResults(DrawingContext dc, Func<double, double> x)
    {
        ResultStripBounds = new Rect(_plot.Left, _plot.Bottom + 7, _plot.Width, 12);
        int bins = Math.Max(1, (int)(_plot.Width / 5));
        ResultBucketCount = Math.Min(Values.Length, bins);
        var wins = new int[ResultBucketCount]; var losses = new int[ResultBucketCount]; var total = new int[ResultBucketCount];
        for (int i = 0; i < Values.Length; i++)
        {
            int bin = Math.Clamp((int)((x(At(i)) - _plot.Left) / _plot.Width * ResultBucketCount), 0, ResultBucketCount - 1);
            total[bin]++; if (Values[i] == 100) wins[bin]++; else if (Values[i] == 0) losses[bin]++;
        }
        double width = _plot.Width / ResultBucketCount;
        var background = new StreamGeometry(); var winCells = new StreamGeometry(); var lossCells = new StreamGeometry();
        using (var bg = background.Open()) using (var w = winCells.Open()) using (var l = lossCells.Open())
            for (int i = 0; i < ResultBucketCount; i++) if (total[i] > 0)
            {
                var cell = new Rect(_plot.Left + i * width, ResultStripBounds.Top, Math.Max(1, width - 1), ResultStripBounds.Height);
                Rectangle(bg, cell);
                double winHeight = cell.Height * wins[i] / total[i], lossHeight = cell.Height * losses[i] / total[i];
                if (winHeight > 0) Rectangle(w, new Rect(cell.Left, cell.Top, cell.Width, winHeight));
                if (lossHeight > 0) Rectangle(l, new Rect(cell.Left, cell.Bottom - lossHeight, cell.Width, lossHeight));
            }
        foreach (var geometry in new[] { background, winCells, lossCells }) geometry.Freeze();
        dc.DrawGeometry((Brush)FindResource("MutedTextBrush"), null, background);
        dc.DrawGeometry(_primary, null, winCells); dc.DrawGeometry(_secondary, null, lossCells);
        if (width >= 12) for (int i = 0; i < ResultBucketCount; i++) if (total[i] == 1)
        {
            var label = new FormattedText(wins[i] == 1 ? "W" : losses[i] == 1 ? "L" : "—", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 8, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(_plot.Left + i * width + (Math.Max(1, width - 1) - label.Width) / 2, ResultStripBounds.Top));
        }
    }
    private void DrawLead(DrawingContext dc, Func<double, double> x, Func<double, double> y)
    {
        var positiveFill = new StreamGeometry(); var negativeFill = new StreamGeometry();
        var positiveLine = new StreamGeometry(); var negativeLine = new StreamGeometry();
        using (var pf = positiveFill.Open()) using (var nf = negativeFill.Open())
        using (var pl = positiveLine.Open()) using (var nl = negativeLine.Open())
        {
            void Segment(double ax, double a, double bx, double b)
            {
                if (a == 0 && b == 0) return;
                bool positive = a >= 0 && b >= 0;
                var fill = positive ? pf : nf; var line = positive ? pl : nl;
                fill.BeginFigure(new Point(ax, y(0)), true, true); fill.LineTo(new Point(ax, y(a)), true, false);
                fill.LineTo(new Point(bx, y(b)), true, false); fill.LineTo(new Point(bx, y(0)), true, false);
                line.BeginFigure(new Point(ax, y(a)), false, false); line.LineTo(new Point(bx, y(b)), true, false);
                if (positive) PositiveAreaSegments++; else NegativeAreaSegments++;
            }
            for (int i = 1; i < Values.Length; i++)
            {
                double a = Values[i - 1], b = Values[i]; if (!double.IsFinite(a) || !double.IsFinite(b)) continue;
                double ax = x(At(i - 1)), bx = x(At(i));
                if (a * b < 0) { double zero = ax + (bx - ax) * Math.Abs(a) / (Math.Abs(a) + Math.Abs(b)); Segment(ax, a, zero, 0); Segment(zero, 0, bx, b); }
                else Segment(ax, a, bx, b);
            }
        }
        foreach (var geometry in new[] { positiveFill, negativeFill, positiveLine, negativeLine }) geometry.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(42, 90, 193, 244)), null, positiveFill);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(42, 242, 165, 133)), null, negativeFill);
        dc.DrawGeometry(null, new Pen(_primary, 2), positiveLine); dc.DrawGeometry(null, new Pen(_secondary, 2), negativeLine);
        if (Values.Length <= Math.Min(160, _plot.Width / 7)) for (int i = 0; i < Values.Length; i++)
            if (double.IsFinite(Values[i])) dc.DrawEllipse(Values[i] < 0 ? _secondary : _primary, null, new Point(x(At(i)), y(Values[i])), 3, 3);
    }
}
