using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RiotAutoLogin.Controls;
using DataGrid = System.Windows.Controls.DataGrid;
using ListBox = System.Windows.Controls.ListBox;
using UserControl = System.Windows.Controls.UserControl;

internal static class AnalyticsScrollChecks
{
    private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    internal static void Review(Window window, PerformanceView view)
    {
        var table = (DataGrid)view.FindName("PhaseGrid");
        var page = (ScrollViewer)view.FindName("ReviewScroll");
        table.BringIntoView();Flush(window);
        var header = Children(table).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().First();
        double before = page.VerticalOffset;Wheel(header, -120);Flush(window);
        Check(page.VerticalOffset > before, "Wheel over the real Game phases header must scroll the match review down.");
        before = page.VerticalOffset;Wheel(table, 120);Flush(window);
        Check(page.VerticalOffset < before, "Wheel over the real Game phases table must scroll the match review up.");
        Check(table.Items.Count == 3, "Wheel forwarding must leave the phase data intact.");
        page.ScrollToTop();Flush(window);
        Bounded(true);Bounded(false);
        Console.WriteLine("Analytics wheel chaining passed: real Game phases header/body, nested grid/list scrolling, both boundaries, upward/downward handoff and unchanged selection.");
    }
    private static void Bounded(bool useGrid)
    {
        ItemsControl items = useGrid
            ? new DataGrid { IsReadOnly = true, AutoGenerateColumns = true, CanUserAddRows = false, RowHeight = 26 }
            : new ListBox();
        items.Height = 180;items.ItemsSource = Enumerable.Range(0, 200).Select(i => new { Name = "Recorded entry " + i }).ToArray();
        var stack = new StackPanel();stack.Children.Add(new Border { Height = 350 });stack.Children.Add(items);stack.Children.Add(new Border { Height = 800 });
        var page = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var root = new UserControl { Content = page };root.PreviewMouseWheel += NestedScrollWheel.ForwardAtBoundary;
        var window = new Window { Content = root, Width = 600, Height = 400, ShowInTaskbar = false };
        try
        {
            window.Show();Flush(window);page.ScrollToVerticalOffset(330);Flush(window);
            var inner = Children(items).OfType<ScrollViewer>().First();
            Check(inner.ScrollableHeight > 0 && page.ScrollableHeight > 0, "The regression fixture must have independent inner and page scrolling.");
            FrameworkElement Target() => useGrid ? Children(items).OfType<DataGridCell>().First() : Children(items).OfType<ListBoxItem>().First();
            int selected = ((System.Windows.Controls.Primitives.Selector)items).SelectedIndex;
            double outerBefore = page.VerticalOffset, innerBefore = inner.VerticalOffset;
            Wheel(Target(), -120);Flush(window);
            Check(inner.VerticalOffset > innerBefore && page.VerticalOffset == outerBefore, "A long table/list must consume its own scroll before moving the page.");
            inner.ScrollToBottom();Flush(window);outerBefore = page.VerticalOffset;
            Wheel(Target(), -120);Flush(window);
            Check(page.VerticalOffset > outerBefore, "At the bottom of a long table/list, downward wheel must continue on the page.");
            inner.ScrollToTop();Flush(window);outerBefore = page.VerticalOffset;
            Wheel(Target(), 120);Flush(window);
            Check(page.VerticalOffset < outerBefore, "At the top of a long table/list, upward wheel must continue on the page.");
            Check(((System.Windows.Controls.Primitives.Selector)items).SelectedIndex == selected, "Scroll handoff must not change row selection.");
        }
        finally { window.Close(); }
    }
    private static void Wheel(UIElement source, int delta)
    {
        // Reproduce WPF's preview/bubble input pair. A handled preview must not
        // dispatch a second native scroll after the explicit handoff.
        var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = source };
        source.RaiseEvent(e);
        if (!e.Handled) source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = source });
    }
    private static void Flush(Window window) { window.UpdateLayout();window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);window.UpdateLayout(); }
    private static IEnumerable<DependencyObject> Children(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);yield return child;
            foreach (var next in Children(child)) yield return next;
        }
    }
}
