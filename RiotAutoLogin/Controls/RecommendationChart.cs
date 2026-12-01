using RiotAutoLogin.Models;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

internal sealed class RecommendationChart : FrameworkElement
{
    internal PickRecommendation[] Items { get; set; } = Array.Empty<PickRecommendation>();
    internal event Action<PickRecommendation>? Selected;
    private Rect _plot;
    internal RecommendationChart()
    {
        Height = 290; MinWidth = 300; Focusable = true; ClipToBounds = true;
        AutomationProperties.SetName(this, "Personal champion win rates with 95 percent Wilson intervals");
        MouseLeftButtonDown += (_, e) =>
        {
            var point = e.GetPosition(this);
            if (!_plot.Contains(point) || Items.Length == 0) return;
            int row = Math.Clamp((int)((point.Y - _plot.Top) / 42), 0, Math.Min(5, Items.Length) - 1);
            Selected?.Invoke(Items[row]); e.Handled = true;
        };
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth < 200) return;
        Brush text = (Brush)FindResource("TextColorBrush"), muted = (Brush)FindResource("MutedTextBrush"), accent = (Brush)FindResource("AccentBrush");
        void Write(string value, double x, double y, Brush brush, double size = 11) => dc.DrawText(new FormattedText(value,
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
        if (Items.Length == 0) { Write("Import games in the chosen queue and role to build a shortlist.", 4, 25, muted); return; }
        int count = Math.Min(5, Items.Length);
        _plot = new Rect(135, 14, Math.Max(30, ActualWidth - 196), count * 42);
        double X(double value) => _plot.Left + value / 100 * _plot.Width;
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(55, 74, 94)), 1);
        foreach (int value in new[] { 0, 20, 40, 60, 80, 100 })
        {
            dc.DrawLine(grid, new Point(X(value), _plot.Top), new Point(X(value), _plot.Bottom));
            var label = new FormattedText(value + "%", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(X(value) - label.Width / 2, _plot.Bottom + 8));
        }
        for (int i = 0; i < count; i++)
        {
            var item = Items[i]; double y = _plot.Top + i * 42 + 19;
            Brush brush = item.Supported ? accent : muted;
            Write(item.Champion, 0, y - 14, text, 12); Write(item.Games + " games", 0, y + 2, muted, 10);
            dc.DrawLine(new Pen(brush, 2), new Point(X(item.Lower), y), new Point(X(item.Upper), y));
            foreach (double end in new[] { item.Lower, item.Upper }) dc.DrawLine(new Pen(brush, 1.5), new Point(X(end), y - 5), new Point(X(end), y + 5));
            dc.DrawEllipse(brush, new Pen(text, 1), new Point(X(item.WinRate), y), 4, 4);
            Write(item.WinRate.ToString("F0") + "%", _plot.Right + 9, y - 7, text);
        }
    }
}
