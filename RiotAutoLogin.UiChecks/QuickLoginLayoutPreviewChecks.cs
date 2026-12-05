using RiotAutoLogin;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ComboBox = System.Windows.Controls.ComboBox;
using TabControl = System.Windows.Controls.TabControl;

internal static class QuickLoginLayoutPreviewChecks
{
    private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    internal static void Run(MainWindow window)
    {
        var preview = (FrameworkElement)window.FindName("quickLoginLayoutPreview");
        var count = (ComboBox)window.FindName("quickLoginPreviewCount");
        var cards = (ItemsControl)window.FindName("icLoginAccounts");
        var all = (ItemsControl)window.FindName("lbLoginAccounts");
        var editor = (ItemsControl)window.FindName("lbAccounts");
        var tabs = (TabControl)window.FindName("mainTabs");
        var previousTab = tabs.SelectedItem;
        bool wasVisible = window.IsVisible;
        double previousWidth = window.Width, previousHeight = window.Height;
        if (!BuildChannel.IsDevelopment)
        {
            var source = cards.ItemsSource;
            Check(preview.Visibility == Visibility.Collapsed, "Stable must not expose developer layout controls.");
            count.SelectedIndex = 2;
            Check(ReferenceEquals(cards.ItemsSource, source), "A hidden developer selector must not filter stable account cards.");
            count.SelectedIndex = 0;return;
        }
        var previousEditor = editor.ItemsSource;var previousAll = all.ItemsSource;var previousCards = cards.ItemsSource;
        var loader = AccountCardArtwork.LoadArtwork;
        string accountFile = Path.Combine(AccountService.DataDirectory, "accounts.json");
        byte[]? saved = File.Exists(accountFile) ? File.ReadAllBytes(accountFile) : null;
        var accounts = Enumerable.Range(1, 8).Select(i => new Account
        {
            AccountName = "preview-" + i, GameName = "Preview account " + i, TagLine = "TEST", Region = i % 2 == 0 ? "eun1" : "euw1",
            QueueRanks = new() { [RankedQueue.SoloDuo] = new RankData { Tier = "GOLD", Rank = "II", Wins = 8, Losses = 2 } }
        }).ToList();
        try
        {
            string art = Path.GetFullPath(Path.Combine("build", "account-art", "Ahri.jpg"));
            var image = File.Exists(art) ? AccountArtworkAssets.ReadAvatar(art) : null;
            AccountCardArtwork.LoadArtwork = _ => Task.FromResult(new AccountArtwork(image, "Ahri", "Synthetic preview fixture"));
            tabs.SelectedIndex = 0;window.Show();window.UpdateLayout();
            UIService.RefreshAccountLists(window, accounts);UIService.UpdateTotalGameStats(window, accounts);
            window.ApplyQuickLoginLayoutPreview();
            string total = ((TextBlock)window.FindName("txtStatsGamesValue")).Text;
            Check(preview.IsVisible && cards.Items.Count == 8, "DEV starts with the complete account chooser.");
            foreach (int limit in new[] { 1, 2, 3, 0 })
            {
                count.SelectedIndex = limit;window.UpdateLayout();
                Check(cards.Items.Count == (limit == 0 ? 8 : limit), "The DEV selector must render the requested number of real cards.");
                Check(cards.Items.Cast<Account>().SequenceEqual(limit == 0 ? accounts : accounts.Take(limit)), "Preview cards preserve the original login account objects and order.");
                Check(all.Items.Count == 8 && editor.Items.Count == 8 && ((TextBlock)window.FindName("txtStatsGamesValue")).Text == total,
                    "Preview must retain all accounts in the editor/popup source and keep full-account statistics.");
                if (limit > 0)
                {
                    window.Width = 960;window.Height = 640;window.UpdateLayout();
                    var viewer = (FrameworkElement)window.FindName("svQuickLogin");
                    var viewport = viewer.TransformToAncestor(window).TransformBounds(new Rect(viewer.RenderSize));viewport.Inflate(1, 1);
                    for (int i = 0; i < limit; i++)
                    {
                        var presenter = (ContentPresenter)cards.ItemContainerGenerator.ContainerFromIndex(i);
                        var card = (FrameworkElement)cards.ItemTemplate.FindName("AccountCard", presenter);
                        Check(viewport.Contains(card.TransformToAncestor(window).TransformBounds(new Rect(card.RenderSize))), "Preview cards must remain fully visible beside the DEV controls in a small window.");
                    }
                    if (limit == 2)
                    {
                        var presenter = (ContentPresenter)cards.ItemContainerGenerator.ContainerFromIndex(0);
                        var artwork = (AccountCardArtwork)cards.ItemTemplate.FindName("AccountArt", presenter);
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (image != null && artwork.ArtworkImage == null && clock.Elapsed.TotalSeconds < 5)
                            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                        AccountGridChecks.Capture(window, "account-chooser-dev-preview.png");
                    }
                    window.Width = previousWidth;window.Height = previousHeight;window.UpdateLayout();
                }
            }
            count.SelectedIndex = 3;
            accounts.RemoveAt(0);UIService.RefreshAccountLists(window, accounts);window.ApplyQuickLoginLayoutPreview();
            Check(cards.Items.Count == 3 && ReferenceEquals(cards.Items[0], accounts[0]) && all.Items.Count == 7,
                "Refreshing saved accounts must retain preview mode and show the current real accounts.");
            accounts.RemoveRange(1, accounts.Count - 1);UIService.RefreshAccountLists(window, accounts);window.ApplyQuickLoginLayoutPreview();
            Check(cards.Items.Count == 1 && ((TextBlock)window.FindName("quickLoginPreviewHint")).Text == "1 of 1 accounts",
                "A preview larger than the account collection must show its actual count.");
            Check(saved == null ? !File.Exists(accountFile) : File.ReadAllBytes(accountFile).SequenceEqual(saved), "Layout preview must not save or remove credentials/accounts.");
            var fresh = new MainWindow();
            try { Check(((ComboBox)fresh.FindName("quickLoginPreviewCount")).SelectedIndex == 0, "Layout preview must reset to all accounts in a new window."); }
            finally { fresh.Close(); }
            Console.WriteLine("Developer chooser preview passed: 1/2/3/all, real login identity, full editor/popup and totals, account-list refresh, short lists, unchanged saved credentials and per-window reset.");
        }
        finally
        {
            count.SelectedIndex = 0;AccountCardArtwork.LoadArtwork = loader;
            editor.SetCurrentValue(ItemsControl.ItemsSourceProperty, previousEditor);all.SetCurrentValue(ItemsControl.ItemsSourceProperty, previousAll);
            cards.SetCurrentValue(ItemsControl.ItemsSourceProperty, previousCards);tabs.SelectedItem = previousTab;
            window.Width = previousWidth;window.Height = previousHeight;
            if (!wasVisible) window.Hide();
        }
    }
}
