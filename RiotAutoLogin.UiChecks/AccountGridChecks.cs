using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RiotAutoLogin;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using RiotAutoLogin.Controls;
using TabControl = System.Windows.Controls.TabControl;
using Image = System.Windows.Controls.Image;
using Size = System.Windows.Size;

internal static class AccountGridChecks
{
    public static void Run(MainWindow window, TabControl tabs)
    {
        CheckColumnBreakpoints();
        var list = (ItemsControl)window.FindName("icLoginAccounts");
        var viewer = (ScrollViewer)window.FindName("svQuickLogin");
        var summary = (FrameworkElement)window.FindName("statsPanel");
        var previousItems = list.ItemsSource;
        var previousTab = tabs.SelectedItem;
        var previousSize = new Size(window.Width, window.Height);
        var previousMinimum = new Size(window.MinWidth, window.MinHeight);
        var artworkLoader = AccountCardArtwork.LoadArtwork;
        int imageRequests = 0;
        var requests = new List<AccountArtworkRequest>();
        var pictures = new Dictionary<(string Champion, int Size), ImageSource?>();
        string[] championFixtures = ["Ahri", "Lux", "Yasuo", "Caitlyn", "Ezreal", "LeeSin", "Thresh", "Ashe"];
        AccountCardArtwork.LoadArtwork = request =>
        {
            imageRequests++;
            requests.Add(request);
            int.TryParse(request.Identity.Split('#')[^1].TrimStart('R'), out int accountNumber);
            string champion = championFixtures[Math.Max(0, accountNumber - 1) % championFixtures.Length];
            string path = Path.GetFullPath(Path.Combine("build", "account-art", champion + ".jpg"));
            if (!pictures.TryGetValue((champion, request.PixelSize), out var source))
                pictures[(champion, request.PixelSize)] = source = File.Exists(path) ? AccountArtworkAssets.ReadAvatar(path, request.PixelSize) : null;
            return Task.FromResult(new AccountArtwork(source, champion, "Preview fixture · synthetic account history"));
        };
        string[] names = ["Ashen Fox", "Night Orchard", "North Star", "Pocket Support", "Juniper", "River Ward", "Weekend Crew", "A longer summoner name"];
        string[] tiers = ["IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND", "MASTER", "GRANDMASTER", "CHALLENGER"];
        var accounts = Enumerable.Range(0, 20).Select(i => new Account
        {
            GameName = names[i % names.Length], TagLine = $"R{i + 1}", Region = i % 2 == 0 ? "euw1" : "eun1",
            QueueRanks = new() { [RankedQueue.SoloDuo] = new RankData
            {
                Tier = tiers[i % tiers.Length], Rank = i < 7 ? "II" : "", LeaguePoints = 38 + i,
                Wins = 24 + i, Losses = 16 + i
            } }
        }).ToList();
        for (int i = 0; i < 7; i++)
            accounts[i].ApplyOpponentRanks(RankedQueue.SoloDuo, new OpponentRankSummary
            {
                MeanRankPosition = 350 + i * 400, Games = 10, RankedOpponents = 45,
                TotalOpponents = 50, UpdatedUtc = DateTime.UtcNow
            });
        try
        {
            tabs.SelectedIndex = 0;
            var eight = accounts.Take(8).ToList();
            list.SetCurrentValue(ItemsControl.ItemsSourceProperty, eight);
            foreach (var size in new[] { previousSize, new Size(window.MinWidth, window.MinHeight) })
            {
                window.Width = size.Width;
                window.Height = size.Height;
                window.UpdateLayout();
                viewer.ScrollToTop();window.UpdateLayout();
                int columns = Children(list).OfType<AccountChooserPanel>().Single().Columns;
                for (int i = 0; i < columns; i++)
                    CheckVisibleCard(i);
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                    for (int i = 0; i < columns; i++) AwaitArtwork(i);
                viewer.ScrollToBottom();window.UpdateLayout();CheckVisibleCard(eight.Count - 1);
                viewer.ScrollToTop();window.UpdateLayout();
            }

            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                UIService.UpdateTotalGameStats(window, eight, RankedQueue.SoloDuo);
                window.UpdateLayout();
                Capture(window, "account-grid-preview.png");
                foreach (var account in eight)
                {
                    account.AnnualCs.CompletedUntil = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    account.AnnualCs.YearStart = AnnualCs.StartOfYear(DateTimeOffset.UtcNow);
                    for (int game = 0; game < 120; game++)
                        account.AnnualCs.Matches["sample-" + game] = new CsMatch { Cs = 205, Seconds = 1740, Started = DateTimeOffset.UtcNow.AddDays(-game * 2).ToUnixTimeSeconds() };
                }
                var farm = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("btnStatsFarm");
                farm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                UIService.UpdateAnnualCsStats(window, eight);
                if (((TextBlock)window.FindName("txtCsTotal")).Text == "—") throw new Exception("Annual CS preview did not bind.");
                if (((TextBlock)window.FindName("txtCsPeriod")).Text != $"Total CS · {DateTime.Now.Year}")
                    throw new Exception("Farming must identify the current calendar year.");
                Capture(window, "farm-statistics-preview.png");
                var results = (System.Windows.Controls.Primitives.ToggleButton)window.FindName("btnStatsResults");
                results.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }

            if (requests.Any(r => r.PixelSize != 512)) throw new Exception("Compact cards must use smaller artwork decodes.");
            window.MinWidth = 960;window.MinHeight = 640;
            foreach (int count in new[] { 1, 2, 3 })
            {
                list.SetCurrentValue(ItemsControl.ItemsSourceProperty, accounts.Take(count).ToList());
                foreach (var size in new[] { previousSize, previousMinimum, new Size(960, 640) })
                {
                    window.Width = size.Width;window.Height = size.Height;viewer.ScrollToTop();window.UpdateLayout();
                    window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);window.UpdateLayout();
                    for (int i = 0; i < count; i++)
                    {
                        CheckVisibleCard(i);
                        var card = Element<Border>(i, "AccountCard");
                        if (!AccountChooserPanel.GetIsShowcase(card) || Element<Grid>(i, "AccountHero").ActualHeight < 96 || card.ActualWidth < viewer.ActualWidth / count - 16)
                            throw new Exception("Few-account cards must use the available width and substantial artwork height.");
                        var action = Element<System.Windows.Controls.Button>(i, "LoginCardAction");
                        if (!action.Focusable || !action.IsTabStop || !ReferenceEquals(action.Tag, accounts[i]) || System.Windows.Automation.AutomationProperties.GetName(action).Length == 0)
                            throw new Exception("The full account card must remain a named keyboard-accessible login button.");
                        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
                        {
                            var art = Element<AccountCardArtwork>(i, "AccountArt");
                            var waiting = System.Diagnostics.Stopwatch.StartNew();
                            while (art.ArtworkImage == null && waiting.Elapsed.TotalSeconds < 5)
                            {
                                // Loaded queues decoration after first render; await that completion,
                                // rather than assuming a single dispatcher drain has already run it.
                                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);Thread.Sleep(1);
                            }
                            if (art.ArtworkImage == null) throw new Exception($"Native preview must render champion artwork: {count} accounts, {size.Width}px, loaded={art.IsLoaded}, visible={art.IsVisible}, requests={imageRequests}.");
                        }
                    }
                    Capture(window, $"account-chooser-{count}-{size.Width:0}-preview.png");
                }
            }
            window.MinWidth = previousMinimum.Width;window.MinHeight = previousMinimum.Height;
            window.Width = previousMinimum.Width;window.Height = previousMinimum.Height;

            // The target large-account collection: useful art without eagerly
            // reading histories/decoding images below the scroll viewport.
            window.MinWidth = 960;window.MinHeight = 640;window.Width = 960;window.Height = 640;
            var fifteen = accounts.Take(15).ToList();list.SetCurrentValue(ItemsControl.ItemsSourceProperty, fifteen);
            UIService.UpdateTotalGameStats(window, fifteen, RankedQueue.SoloDuo);
            viewer.ScrollToTop();window.UpdateLayout();window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            string lastIdentity = AnnualCsStore.Identity(fifteen[^1]);
            if (requests.Any(r => r.Identity == lastIdentity) || Element<AccountCardArtwork>(14, "AccountArt").ArtworkImage != null)
                throw new Exception("Off-screen compact cards must not load artwork before entering the viewport.");
            Capture(window, "account-chooser-15-960-preview.png");
            viewer.ScrollToBottom();window.UpdateLayout();
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") AwaitArtwork(14);
            CheckVisibleCard(14);
            viewer.ScrollToTop();window.UpdateLayout();window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            if (Element<AccountCardArtwork>(14, "AccountArt").ArtworkImage != null)
                throw new Exception("A compact card must release its displayed bitmap outside the viewport.");
            // Hosted Windows may only have a 1024×768 desktop. As in the
            // Analytics wide-layout checks, minimum size wins native tracking
            // limits so this is a real 1500×1000 layout, not a coerced 1044px one.
            window.MinWidth = 1500;window.MinHeight = 1000;
            window.Width = 1500;window.Height = 1000;viewer.ScrollToTop();window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);window.UpdateLayout();
            var panel = Children(list).OfType<AccountChooserPanel>().Single();
            if (panel.Columns != 5) throw new Exception($"Fifteen accounts must use five columns at this width: columns={panel.Columns}, window={window.ActualWidth}×{window.ActualHeight}, viewer={viewer.ActualWidth}, panel={panel.ActualWidth}, requested={window.Width}.");
            for (int i = 0; i < panel.Columns; i++)
            {
                CheckVisibleCard(i);
                if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") AwaitArtwork(i);
            }
            Capture(window, "account-chooser-15-1500-preview.png");
            viewer.ScrollToBottom();window.UpdateLayout();CheckVisibleCard(14);

            // Same production template, real WPF layout, multiple window sizes
            // and counts. Minimum tracking sizes also work on small CI desktops.
            foreach (var sample in new[]
            {
                (Count: 2, Width: 1120, Height: 760), (Count: 3, Width: 1500, Height: 1000),
                (Count: 8, Width: 1120, Height: 760), (Count: 8, Width: 1500, Height: 1000),
                (Count: 9, Width: 1120, Height: 760), (Count: 9, Width: 1500, Height: 1000),
                (Count: 15, Width: 1120, Height: 760), (Count: 15, Width: 1500, Height: 1000),
                (Count: 15, Width: 1920, Height: 1080)
            })
            {
                window.MinWidth = sample.Width;window.MinHeight = sample.Height;
                window.Width = sample.Width;window.Height = sample.Height;
                var sampleAccounts = accounts.Take(sample.Count).ToList();
                list.SetCurrentValue(ItemsControl.ItemsSourceProperty, sampleAccounts);
                UIService.UpdateTotalGameStats(window, sampleAccounts, RankedQueue.SoloDuo);
                viewer.ScrollToTop();window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);window.UpdateLayout();
                panel = Children(list).OfType<AccountChooserPanel>().Single();
                if (sample.Count == 9 && panel.Columns != (sample.Width == 1120 ? 4 : 5))
                    throw new Exception($"Nine accounts must retain the four-column breakpoint before five: width={sample.Width}, columns={panel.Columns}.");
                for (int i = 0; i < sample.Count; i++)
                {
                    if (sample.Count > 3)
                    {
                        var hero = Element<Grid>(i, "AccountHero");
                        var identity = Element<Grid>(i, "AccountIdentity");
                        if (hero.ActualHeight < 144 || hero.ActualHeight > 184 || hero.ActualHeight / hero.ActualWidth < .48 ||
                            identity.VerticalAlignment != VerticalAlignment.Bottom || Element<Border>(i, "ArtShade").Visibility != Visibility.Collapsed)
                            throw new Exception("Compact artwork must have a substantial clear image area above the bottom identity strip.");
                    }
                    if (i < panel.Columns) CheckVisibleCard(i);
                    if (Element<AccountCardArtwork>(i, "AccountArt").InArtworkViewport && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") AwaitArtwork(i);
                }
                Capture(window, $"account-chooser-gallery-{sample.Count}-{sample.Width}x{sample.Height}-preview.png");
                viewer.ScrollToBottom();window.UpdateLayout();CheckVisibleCard(sample.Count - 1);
                Capture(window, $"account-chooser-gallery-{sample.Count}-{sample.Width}x{sample.Height}-bottom-preview.png");
            }
            window.MinWidth = previousMinimum.Width;window.MinHeight = previousMinimum.Height;
            window.Width = previousMinimum.Width;window.Height = previousMinimum.Height;

            list.SetCurrentValue(ItemsControl.ItemsSourceProperty, accounts);
            window.UpdateLayout();
            for (int i = 0; i < tiers.Length; i++)
                CheckEmblem(i, tiers[i]);
            accounts[0].SelectedQueue = RankedQueue.RankedFives;
            accounts[0].RefreshRankDisplay();
            window.UpdateLayout();
            CheckOpponentRank(Element<ContentPresenter>(0, "OpponentRank"), "—");
            if (Element<Image>(0, "RankEmblem").IsVisible)
                throw new Exception("The Solo/Duo emblem remained on an unsynced Ranked 5s card.");
            accounts[0].ApplyRanks(new() { [RankedQueue.RankedFives] = new RankData { Tier = "EMERALD", Wins = 9 } });
            window.UpdateLayout();
            CheckEmblem(0, "EMERALD");
            accounts[0].ApplyOpponentRanks(RankedQueue.RankedFives, new OpponentRankSummary
            {
                MeanRankPosition = 2100, Games = 8, RankedOpponents = 40, TotalOpponents = 40, UpdatedUtc = DateTime.UtcNow
            });
            window.UpdateLayout();
            CheckOpponentRank(Element<ContentPresenter>(0, "OpponentRank"), "EMERALD III");
            CheckWinRate(Element<ContentPresenter>(0, "WinRate"), 1);
            accounts[0].ApplyRanks(new() { [RankedQueue.RankedFives] = new RankData { Tier = "EMERALD", Losses = 9 } });
            window.UpdateLayout();
            CheckWinRate(Element<ContentPresenter>(0, "WinRate"), 0);
            accounts[0].ApplyRanks(new() { [RankedQueue.RankedFives] = new RankData { Tier = "UNRANKED" } });
            window.UpdateLayout();
            CheckWinRate(Element<ContentPresenter>(0, "WinRate"), null);
            if (viewer.ScrollableHeight <= 0)
                throw new Exception("The overflow fixture did not create a scrollable account grid.");
            viewer.ScrollToBottom();
            window.UpdateLayout();
            CheckVisibleCard(accounts.Count - 1);
            Console.WriteLine("Taller illustrated cards scroll above the footer at default and minimum sizes. Nine native layout previews cover 2, 3, 8, 9 and 15 accounts, including four-column regression cases; all ten emblems and queue updates remain intact.");
        }
        finally
        {
            AccountCardArtwork.LoadArtwork = artworkLoader;
            list.SetCurrentValue(ItemsControl.ItemsSourceProperty, previousItems);
            tabs.SelectedItem = previousTab;
            window.MinWidth = previousMinimum.Width;window.MinHeight = previousMinimum.Height;
            window.Width = previousSize.Width;
            window.Height = previousSize.Height;
        }

        T Element<T>(int index, string name) where T : FrameworkElement
        {
            var presenter = (ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(index);
            return (T)list.ItemTemplate.FindName(name, presenter);
        }
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));

        void AwaitArtwork(int index)
        {
            var art = Element<AccountCardArtwork>(index, "AccountArt");var clock = System.Diagnostics.Stopwatch.StartNew();
            while (art.ArtworkImage == null && clock.Elapsed.TotalSeconds < 5)
            { window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);Thread.Sleep(1); }
            if (art.ArtworkImage == null) throw new Exception($"Visible account {index} must display its artwork.");
        }

        void CheckVisibleCard(int index)
        {
            Rect card = Bounds(Element<Border>(index, "AccountCard"));
            Rect stats = Bounds(Element<Border>(index, "AccountStats"));
            Rect winRate = Bounds(Element<ContentPresenter>(index, "WinRate"));
            Rect opponents = Bounds(Element<ContentPresenter>(index, "OpponentRank"));
            Rect viewport = Bounds(viewer);
            viewport.Inflate(1, 1); // Allow layout rounding at non-integer display scales.
            if (card.IsEmpty || stats.Height < 12 || winRate.Height < 10 || !viewport.Contains(card) ||
                !card.Contains(stats) || !card.Contains(winRate) || !card.Contains(opponents) || card.Bottom > Bounds(summary).Top + 1)
                throw new Exception($"Account {index + 1} or its stats are clipped at {window.ActualWidth} × {window.ActualHeight}. Card {card}, stats {stats}, viewport {viewport}.");
        }
        void CheckEmblem(int index, string tier)
        {
            var image = Element<Image>(index, "RankEmblem");
            if (image.Visibility != Visibility.Visible || image.Source is not BitmapImage bitmap || bitmap.PixelWidth <= 0 ||
                !bitmap.UriSource.AbsolutePath.EndsWith($"/{tier.ToLowerInvariant()}.png", StringComparison.Ordinal))
                throw new Exception($"Missing or incorrect {tier} emblem.");
        }
    }

    private static void CheckColumnBreakpoints()
    {
        foreach (int count in new[] { 5, 6, 9, 15 })
        {
            var panel = new AccountChooserPanel();
            for (int i = 0; i < count; i++) panel.Children.Add(new Border { Height = 260 });
            foreach (var sample in new[] { (Width: 879, Columns: 3), (Width: 880, Columns: 4), (Width: 1099, Columns: 4), (Width: 1100, Columns: 5), (Width: 879, Columns: 3) })
            {
                panel.Measure(new Size(sample.Width, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, sample.Width, panel.DesiredSize.Height));
                if (panel.Columns != sample.Columns)
                    throw new Exception($"Account count must not suppress a width breakpoint: {count} accounts, width={sample.Width}, columns={panel.Columns}.");
                var first = (FrameworkElement)panel.Children[0];
                if (System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(first).Top != 0 ||
                    count > sample.Columns && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot((FrameworkElement)panel.Children[sample.Columns]).Top <= 0)
                    throw new Exception("Cards must wrap at the width-selected column count.");
            }
        }
    }

    private static IEnumerable<DependencyObject> Children(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i);yield return child;foreach (var next in Children(child)) yield return next; }
    }

    public static void CheckOpponentRank(ContentPresenter presenter, string expected)
    {
        var label = (TextBlock)presenter.ContentTemplate.FindName("OpponentRankLabel", presenter);
        if (label.Text != expected)
            throw new Exception("The opponent rank display belongs to a different queue.");
    }

    public static void CheckWinRate(ContentPresenter presenter, double? expected)
    {
        var label = (TextBlock)presenter.ContentTemplate.FindName("WinRateLabel", presenter);
        var wins = (Border)presenter.ContentTemplate.FindName("Wins", presenter);
        string expectedLabel = expected.HasValue ? $"{expected.Value:0%} WR" : "—";
        if (label.Text != expectedLabel || Math.Abs(((ScaleTransform)wins.RenderTransform).ScaleX - (expected ?? 0)) > 0.001)
            throw new Exception($"Win-rate text and graphic disagree for {expectedLabel}.");
    }

    public static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        // Complete Loaded/render work without entering ContextIdle startup monitors or update prompts.
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        window.UpdateLayout();
        var image = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory("build");
        using var file = File.Create(Path.Combine("build", name));
        png.Save(file);
    }
}
