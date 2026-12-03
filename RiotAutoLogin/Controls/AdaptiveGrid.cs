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

    protected override Size MeasureOverride(Size constraint)
    {
        int columns = double.IsFinite(constraint.Width) ? Math.Clamp((int)(constraint.Width / MinimumItemWidth), 1, MaximumColumns) : MaximumColumns;
        int count = InternalChildren.Cast<UIElement>().Count(child => child.Visibility != Visibility.Collapsed);
        // Six KPIs become 3+3, not 5+1, on a medium-width window.
        if (count > 0) columns = (int)Math.Ceiling(count / Math.Ceiling((double)count / columns));
        if (Columns != columns) Columns = columns;
        return base.MeasureOverride(constraint);
    }
}
