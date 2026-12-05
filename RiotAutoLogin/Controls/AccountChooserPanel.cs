using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RiotAutoLogin.Controls;

// Few accounts are destinations, rather than empty cells in a four-column list.
public sealed class AccountChooserPanel : Panel
{
    public static readonly DependencyProperty IsShowcaseProperty = DependencyProperty.RegisterAttached(
        "IsShowcase", typeof(bool), typeof(AccountChooserPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static bool GetIsShowcase(DependencyObject value) => (bool)value.GetValue(IsShowcaseProperty);
    public static void SetIsShowcase(DependencyObject value, bool enabled) => value.SetValue(IsShowcaseProperty, enabled);
    public static readonly DependencyProperty HeroHeightProperty = DependencyProperty.RegisterAttached(
        "HeroHeight", typeof(double), typeof(AccountChooserPanel), new FrameworkPropertyMetadata(144d, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static double GetHeroHeight(DependencyObject value) => (double)value.GetValue(HeroHeightProperty);
    public static void SetHeroHeight(DependencyObject value, double height) => value.SetValue(HeroHeightProperty, height);
    public static readonly DependencyProperty ViewportHeightProperty = DependencyProperty.Register(nameof(ViewportHeight), typeof(double), typeof(AccountChooserPanel), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double ViewportHeight { get => (double)GetValue(ViewportHeightProperty); set => SetValue(ViewportHeightProperty, value); }
    private int _columns = 1;
    private double _rowHeight;
    internal int Columns => _columns;
    protected override Size MeasureOverride(Size available)
    {
        var children = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToArray();
        if (children.Length == 0) return new Size();
        bool showcase = children.Length <= 3;
        double width = double.IsFinite(available.Width) ? available.Width : 920;
        _columns = Math.Clamp((int)(width / (showcase ? (children.Length == 3 ? 220 : 260) : 220)), 1, showcase ? children.Length : 6);
        // For example, fifteen accounts use 5×3 instead of 6+6+3.
        if (!showcase) _columns = (int)Math.Ceiling(children.Length / Math.Ceiling(children.Length / (double)_columns));
        double cellWidth = width / _columns;
        _rowHeight = 0;
        foreach (var child in children)
        {
            SetIsShowcase(child, showcase);
            // Keep a recognisable splash above the identity strip. Dense grids
            // scroll instead of squeezing the artwork back into a dark sliver.
            SetHeroHeight(child, showcase ? Math.Clamp((ViewportHeight > 0 ? ViewportHeight : 380) - 166, 96, 238) : Math.Clamp((cellWidth - 10) * .68, 144, 184));
            child.Measure(new Size(cellWidth, double.PositiveInfinity));
            _rowHeight = Math.Max(_rowHeight, child.DesiredSize.Height);
        }
        return new Size(width, _rowHeight * Math.Ceiling(children.Length / (double)_columns));
    }
    protected override Size ArrangeOverride(Size size)
    {
        double width = size.Width / _columns;
        int i = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) { child.Arrange(new Rect()); continue; }
            child.Arrange(new Rect(i % _columns * width, i / _columns * _rowHeight, width, _rowHeight));i++;
        }
        return size;
    }
}
