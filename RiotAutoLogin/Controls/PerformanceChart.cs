using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// Small retained-mode chart; no web view, chart runtime, polling or HTTP.
internal sealed class PerformanceChart : FrameworkElement
{
    internal double[] Values { get; set; } = Array.Empty<double>();
    internal double[] Average { get; set; } = Array.Empty<double>();
    internal string Unit { get; set; } = "";
    internal string XLabel { get; set; } = "Match (oldest → newest)";
    internal double[] XValues { get; set; } = Array.Empty<double>();
    internal string[] Labels { get; set; } = Array.Empty<string>();
    private Rect _plot;
    internal PerformanceChart()
    {
        Height = 210; MinWidth = 240;
        MouseMove += (_, e) =>
        {
            if (Values.Length == 0 || !_plot.Contains(e.GetPosition(this))) { ToolTip = null; return; }
            double fraction = (e.GetPosition(this).X - _plot.Left) / _plot.Width;
            int i = XValues.Length == Values.Length ? Enumerable.Range(0, Values.Length).MinBy(j => Math.Abs(XValues[j] - (XValues[0] + fraction * (XValues[^1] - XValues[0])))) : Math.Clamp((int)Math.Round(fraction * (Values.Length - 1)), 0, Values.Length - 1);
            ToolTip = $"{(Labels.Length > i ? Labels[i] : (i + 1).ToString())}\n{Values[i]:F2} {Unit}" + (Average.Length > i ? $"\n5-game mean: {Average[i]:F2}" : "");
        };
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var foreground = (Brush)FindResource("TextColorBrush");
        var muted = (Brush)FindResource("MutedTextBrush");
        var edge = new Pen((Brush)FindResource("BorderBrush"), 1);
        void Text(string s, double x, double y, Brush? brush = null) => dc.DrawText(new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, brush ?? muted, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
        if (ActualWidth < 150) return;
        _plot = new Rect(64, 25, ActualWidth - 80, Math.Max(40, ActualHeight - 65));
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        Text(Unit, 0, 0);
        if (Values.Length == 0) { Text("No data for this selection", _plot.Left + 10, 70); return; }
        var numbers = Values.Concat(Average).Where(double.IsFinite).ToArray();
        if (numbers.Length == 0) return;
        double low = numbers.Min(), high = numbers.Max(), padding = Math.Max((high - low) * .15, .1);
        low -= padding; high += padding;
        double Y(double v) => _plot.Bottom - (v - low) / (high - low) * _plot.Height;
        double X(int i) => _plot.Left + (XValues.Length == Values.Length && XValues[^1] > XValues[0] ? (XValues[i] - XValues[0]) / (XValues[^1] - XValues[0]) : Values.Length > 1 ? i / (double)(Values.Length - 1) : .5) * _plot.Width;
        for (int i = 0; i <= 3; i++)
        {
            double value = low + (high - low) * i / 3;
            dc.DrawLine(edge, new Point(_plot.Left, Y(value)), new Point(_plot.Right, Y(value)));
            Text(value.ToString(Math.Abs(value) > 100 ? "F0" : "F1"), 0, Y(value) - 7);
        }
        if (low < 0 && high > 0) dc.DrawLine(new Pen(muted, 1) { DashStyle = DashStyles.Dash }, new Point(_plot.Left, Y(0)), new Point(_plot.Right, Y(0)));
        void Series(double[] data, Brush color, bool dots)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(X(0), Y(data[0])), false, false);
                context.PolyLineTo(data.Skip(1).Select((v, i) => new Point(X(i + 1), Y(v))).ToArray(), true, false);
            }
            geometry.Freeze(); dc.DrawGeometry(null, new Pen(color, dots ? 1.5 : 2.5), geometry);
            if (dots) for (int i = 0; i < data.Length; i++) dc.DrawEllipse(color, null, new Point(X(i), Y(data[i])), 2.5, 2.5);
        }
        Series(Values, muted, true);
        if (Average.Length == Values.Length) Series(Average, (Brush)FindResource("AccentBrush"), false);
        foreach (int i in new[] { 0, Values.Length / 2, Values.Length - 1 }.Distinct())
        {
            string label = XValues.Length > i ? XValues[i].ToString("0") : (i + 1).ToString();
            Text(label, Math.Min(_plot.Right - 15, X(i)), _plot.Bottom + 6);
        }
        Text(XLabel, _plot.Left, ActualHeight - 15, foreground);
    }
}
