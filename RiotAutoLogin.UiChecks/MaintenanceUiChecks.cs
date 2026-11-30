using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RiotAutoLogin;
using RiotAutoLogin.Services;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using TabControl = System.Windows.Controls.TabControl;

internal static class MaintenanceUiChecks
{
    internal static void Run()
    {
        string directory = AccountService.DataDirectory;
        Directory.CreateDirectory(directory);
        string accounts = Path.Combine(directory, "accounts.json"), key = Path.Combine(directory, "apikey.txt");
        byte[]? savedAccounts = File.Exists(accounts) ? File.ReadAllBytes(accounts) : null;
        byte[]? savedKey = File.Exists(key) ? File.ReadAllBytes(key) : null;
        string? recovery = null;
        MainWindow? window = null;
        try
        {
            File.WriteAllText(accounts, "{broken-account-file");
            File.WriteAllText(key, "RGAPI-existing-test-key");
            window = new MainWindow();
            recovery = AccountService.RecoveryPath;
            var notice = (FrameworkElement)window.FindName("accountStorageNotice");
            var add = (Button)window.FindName("btnAddAccount");
            if (notice.Visibility != Visibility.Visible || add.IsEnabled || recovery == null || File.ReadAllText(accounts) != "{broken-account-file")
                throw new Exception("Account read failure did not show recovery controls and disable editing.");
            File.WriteAllText(accounts, """[{"AccountName":"restored","GameName":"Restored","TagLine":"TEST","Region":"eun1"}]""");
            var retry = (Button)window.FindName("btnReloadAccounts");
            retry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (notice.Visibility != Visibility.Collapsed || !add.IsEnabled || ((ItemsControl)window.FindName("icLoginAccounts")).Items.Count != 1)
                throw new Exception("Reloading repaired accounts did not restore the account UI.");
            string original = File.ReadAllText(accounts);
            using (var locked = File.Open(accounts, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var save = typeof(MainWindow).GetMethod("SaveAccounts", BindingFlags.Instance | BindingFlags.NonPublic)!;
                if ((bool)save.Invoke(window, new object?[] { null, false })! || notice.Visibility != Visibility.Visible || retry.Visibility != Visibility.Collapsed)
                    throw new Exception("A failed write was not reported in the account UI.");
            }
            if (File.ReadAllText(accounts) != original) throw new Exception("A failed UI save damaged the account file.");
            typeof(MainWindow).GetMethod("SaveAccounts", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, new object?[] { null, false });
            if (notice.Visibility != Visibility.Collapsed) throw new Exception("Successful retry did not clear the storage error.");

            var tabs = (TabControl)window.FindName("mainTabs");
            tabs.SelectedItem = window.FindName("SettingsTab");
            var input = (TextBox)window.FindName("txtApiKey");
            var button = (Button)window.FindName("btnSaveApiKey");
            if (input.Text.Length != 0 || button.IsEnabled || !((TextBlock)window.FindName("txtApiKeyStatus")).Text.Contains("-key"))
                throw new Exception("The saved API key must be described outside an empty replacement input.");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            input.Text = "••••••••••••••••••••-key";
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (button.IsEnabled || File.ReadAllText(key) != "RGAPI-existing-test-key")
                throw new Exception("Empty or masked input changed the saved API key.");
            input.Text = "RGAPI-replacement-test-key";
            if (!button.IsEnabled) throw new Exception("A new API key cannot be saved.");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (File.ReadAllText(key) != "RGAPI-replacement-test-key" || input.Text.Length != 0 || button.IsEnabled)
                throw new Exception("Saving a replacement API key did not clear the input and preserve replacement behavior.");
            Console.WriteLine("Windows account recovery/retry and empty, masked and replacement API-key input checks passed.");
        }
        finally
        {
            window?.Close();
            if (savedAccounts == null) File.Delete(accounts); else File.WriteAllBytes(accounts, savedAccounts);
            if (savedKey == null) File.Delete(key); else File.WriteAllBytes(key, savedKey);
            if (recovery != null) File.Delete(recovery);
            AccountService.LoadAccounts();
        }
    }
}
