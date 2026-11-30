using RiotAutoLogin;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using System.Windows;
using System.Windows.Controls;
using TabControl = System.Windows.Controls.TabControl;
using ListBox = System.Windows.Controls.ListBox;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;

internal static class PerformanceUiChecks
{
    internal static void Run(MainWindow window, TabControl tabs)
    {
        var host = (ContentControl)window.FindName("performanceHost");
        if (host.Content != null) throw new Exception("Analytics must stay lazy during startup.");
        tabs.SelectedItem = window.FindName("PerformanceTab"); window.UpdateLayout();
        if (host.Content is not PerformanceView view) throw new Exception("Analytics navigation did not create its page.");
        var account = new Account { GameName = "Fixture", TagLine = "TEST", Region = "euw1" };
        var history = new PerformanceHistory { Puuid = "fixture" };
        for (int i = 1; i <= 20; i++)
        {
            var match = new PerformanceMatch { Id = "EUW1_" + i, Queue = 420, OwnId = 1, Seconds = i == 1 ? 3900 : 1800, Patch = "16.23", Started = DateTimeOffset.UtcNow.AddDays(-i).ToUnixTimeSeconds() };
            match.Players = Enumerable.Range(1, 10).Select(p => new PerformancePlayer { Id = p, Team = p <= 5 ? 100 : 200, Puuid = p == 1 ? "fixture" : "player-" + p,
                Name = "Player#TEST", Champion = i % 2 == 0 ? "Ahri" : "Orianna", Role = "MIDDLE", Win = i % 3 != 0, Cs = 170 + i, Damage = 18000 + i * 100, Vision = 15, Kills = 4, Deaths = 2, Assists = 8, Items = new() { 3020, 6655 }, Runes = new() { 8112 } }).ToList();
            history.Games[match.Id] = match;
            history.Timelines[match.Id] = new PerformanceTimeline { Lane = new() { new() { Minute = 10, Seconds = 600, Gold = 500, Cs = 8, Xp = 200 }, new() { Minute = 15, Seconds = 900, Gold = 800, Cs = 12, Xp = 300 } }, Events = new() { "10:00 Ahri · killed Orianna" }, Status = "Fixture timeline" };
        }
        view.ShowFixture(account, history); window.UpdateLayout();
        var summary = (TextBlock)view.FindName("Summary"); var matches = (ListBox)view.FindName("Matches");
        var metric = (ComboBox)view.FindName("Metric"); var champions = (DataGrid)view.FindName("ChampionGrid");
        if (!summary.Text.Contains("20 games") || matches.Items.Count != 20 || champions.Items.Count != 2) throw new Exception("Analytics did not render the saved sample.");
        foreach (string field in new[] { "Accounts", "Queue", "Role", "Champion", "Patch", "Period", "Metric", "LaneMetric" })
        {
            var combo = (ComboBox)view.FindName(field); combo.ApplyTemplate();
            if (combo.Template.FindName("FieldChrome", combo) is not Border { Background: System.Windows.Media.SolidColorBrush brush } ||
                brush.Color != ((System.Windows.Media.SolidColorBrush)window.FindResource("SecondaryBackgroundBrush")).Color)
                throw new Exception("Analytics filter lost its dark readable surface: " + field);
            if (combo.IsVisible && (combo.ActualHeight > 40 || Descendants(combo).OfType<TextBlock>().Any(t => t.Text.Contains("Choice {") || t.Text.Contains("Option {"))))
                throw new Exception("Analytics selected value must show its label on a single line: " + field);
        }
        var queue = (ComboBox)view.FindName("Queue"); queue.IsDropDownOpen = true; window.UpdateLayout();
        queue.SelectedIndex = 1; queue.IsDropDownOpen = false; window.UpdateLayout();
        if (matches.Items.Count != 20) throw new Exception("Queue popup selection did not preserve the correct games.");
        queue.SelectedIndex = 0;
        metric.SelectedIndex = 1; window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-overview-preview.png");
        matches.SelectedIndex = 0; window.UpdateLayout();
        if (((DataGrid)view.FindName("BlueTeam")).Items.Count != 5 || ((DataGrid)view.FindName("RedTeam")).Items.Count != 5 ||
            !((TextBlock)view.FindName("DetailStats")).Text.Contains("65:00") || !((TextBlock)view.FindName("Early10")).Text.Contains("500") || !((TextBlock)view.FindName("BuildDetails")).Text.Contains("3020"))
            throw new Exception("Match detail, builds or saved early game did not render.");
        ((ComboBox)view.FindName("LaneMetric")).SelectedIndex = 2; window.UpdateLayout();
        var scroll = FindScroll(view); scroll.ScrollToEnd(); window.UpdateLayout();
        AccountGridChecks.Capture(window, "performance-match-preview.png");
        ((ComboBox)view.FindName("Queue")).SelectedIndex = 2; window.UpdateLayout();
        if (matches.Items.Count != 0 || !summary.Text.Contains("No imported")) throw new Exception("Changing filters did not produce the correct empty state.");
        ((ComboBox)view.FindName("Queue")).SelectedIndex = 0;
        if (view.ActualWidth > window.ActualWidth || scroll.ScrollableWidth > 1) throw new Exception("Analytics clips at minimum window size.");
        Console.WriteLine("Analytics UI checks passed: lazy page, cached sample, local filters, champion table, both teams, builds, saved timeline and empty state.");
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
    private static ScrollViewer FindScroll(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer scroll && scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto) return scroll;
            try { return FindScroll(child); } catch (InvalidOperationException) { }
        }
        throw new InvalidOperationException("Analytics scroll surface missing.");
    }
}
