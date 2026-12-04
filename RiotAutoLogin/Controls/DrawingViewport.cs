using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// WPF still calls OnRender for off-screen children of a scrolling StackPanel on resize.
// Keep their previous scene and rebuild it only when it enters the viewport again.
internal sealed class DrawingViewport
{
    private readonly FrameworkElement _owner;
    private ScrollViewer? _scroll;
    private bool _inside = true;
    internal DrawingViewport(FrameworkElement owner)
    {
        _owner = owner; owner.Loaded += (_, _) => Attach(); owner.Unloaded += (_, _) => Detach();
    }
    private void Attach()
    {
        Detach();
        for (DependencyObject? node = VisualTreeHelper.GetParent(_owner); node != null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer scroll) { _scroll = scroll; scroll.ScrollChanged += OnScroll; break; }
        _inside = true; _owner.InvalidateVisual();
    }
    private void Detach() { if (_scroll != null) _scroll.ScrollChanged -= OnScroll; _scroll = null; }
    internal bool CanDraw()
    {
        if (_scroll == null || _scroll.ActualWidth <= 0 || _scroll.ActualHeight <= 0) return true;
        try
        {
            var bounds = _owner.TransformToAncestor(_scroll).TransformBounds(new Rect(_owner.RenderSize));
            _inside = bounds.IntersectsWith(new Rect(0, 0, _scroll.ActualWidth, _scroll.ActualHeight));
        }
        catch (InvalidOperationException) { _inside = true; }
        return _inside;
    }
    private void OnScroll(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, _scroll)) return;
        bool previous = _inside;
        if (CanDraw() && !previous) _owner.InvalidateVisual();
    }
}
