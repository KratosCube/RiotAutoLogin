using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace RiotAutoLogin.Controls;

// Reflow at measurement time, using the space inside the card/scrollbar rather
// than the outer window. Font and artwork sizes stay unchanged at every width.
public sealed class AdaptiveGrid : UniformGrid
{
    public static readonly DependencyProperty MinimumItemWidthProperty = DependencyProperty.Register(
        nameof(MinimumItemWidth), typeof(double), typeof(AdaptiveGrid), new FrameworkPropertyMetadata(280.0, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double width && double.IsFinite(width) && width > 0);
    public static readonly DependencyProperty MaximumColumnsProperty = DependencyProperty.Register(
        nameof(MaximumColumns), typeof(int), typeof(AdaptiveGrid), new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is int columns && columns > 0);
    public double MinimumItemWidth { get => (double)GetValue(MinimumItemWidthProperty); set => SetValue(MinimumItemWidthProperty, value); }
    public int MaximumColumns { get => (int)GetValue(MaximumColumnsProperty); set => SetValue(MaximumColumnsProperty, value); }
    public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.Register(
        nameof(ColumnSpacing), typeof(double), typeof(AdaptiveGrid), new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double gap && double.IsFinite(gap) && gap >= 0);
    public double ColumnSpacing { get => (double)GetValue(ColumnSpacingProperty); set => SetValue(ColumnSpacingProperty, value); }
    private int _rows = 1;

    protected override Size MeasureOverride(Size constraint)
    {
        int columns = double.IsFinite(constraint.Width) ? Math.Clamp((int)((constraint.Width + ColumnSpacing) / (MinimumItemWidth + ColumnSpacing)), 1, MaximumColumns) : MaximumColumns;
        int count = InternalChildren.Cast<UIElement>().Count(child => child.Visibility != Visibility.Collapsed);
        // Six KPIs become 3+3, not 5+1, on a medium-width window.
        if (count > 0) columns = (int)Math.Ceiling(count / Math.Ceiling((double)count / columns));
        if (Columns != columns) Columns = columns;
        _rows = Math.Max(1, (int)Math.Ceiling((double)count / columns));
        double gap = ColumnSpacing * (columns - 1);
        var cell = new Size(double.IsFinite(constraint.Width) ? Math.Max(0, (constraint.Width - gap) / columns) : double.PositiveInfinity,
            double.IsFinite(constraint.Height) ? constraint.Height / _rows : double.PositiveInfinity);
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(cell);
            if (child.Visibility == Visibility.Collapsed) continue;
            width = Math.Max(width, child.DesiredSize.Width); height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width * columns + gap, height * _rows);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = Math.Max(0, (finalSize.Width - ColumnSpacing * (Columns - 1)) / Columns), height = finalSize.Height / _rows;
        int index = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { child.Arrange(new Rect()); continue; }
            child.Arrange(new Rect(index % Columns * (width + ColumnSpacing), index / Columns * height, width, height)); index++;
        }
        return finalSize;
    }
}
