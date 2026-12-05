using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// WPF list/grid ScrollViewers consume the wheel even when they have nothing to
// scroll. Chain only at their vertical boundary, preserving native scrolling
// and virtualization inside long tables/lists.
internal static class NestedScrollWheel
{
    internal static void ForwardAtBoundary(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not DependencyObject source) return;
        var target = Parents(source).FirstOrDefault(p => p is DataGrid or ListBox);
        if (target == null) return;
        var inner = Viewer(target);
        if (inner != null && CanMove(inner, e.Delta)) return;
        var outer = Parents(Parent(target)).OfType<ScrollViewer>().FirstOrDefault(v => CanMove(v, e.Delta));
        if (outer == null) return;
        e.Handled = true;
        // Begin a bubbling event at the outer viewer, outside the consuming
        // child. Native wheel settings and trackpad delta are retained.
        outer.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        { RoutedEvent = UIElement.MouseWheelEvent, Source = outer });
    }
    private static bool CanMove(ScrollViewer viewer, int delta) =>
        delta > 0 ? viewer.VerticalOffset > .001 : viewer.VerticalOffset < viewer.ScrollableHeight - .001;
    private static ScrollViewer? Viewer(DependencyObject node)
    {
        if (node is ScrollViewer viewer) return viewer;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Viewer(VisualTreeHelper.GetChild(node, i)) is { } child) return child;
        return null;
    }
    private static IEnumerable<DependencyObject> Parents(DependencyObject? node)
    {
        for (; node != null; node = Parent(node)) yield return node;
    }
    private static DependencyObject? Parent(DependencyObject node) => node is ContentElement content
        ? ContentOperations.GetParent(content) ?? (content as FrameworkContentElement)?.Parent
        : VisualTreeHelper.GetParent(node);
}
