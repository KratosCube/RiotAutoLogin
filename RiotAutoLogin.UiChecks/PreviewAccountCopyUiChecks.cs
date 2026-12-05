using RiotAutoLogin;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using TabControl = System.Windows.Controls.TabControl;

internal static class PreviewAccountCopyUiChecks
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    internal static void Run()
    {
        Check(BuildChannel.IsDevelopment, "The copy UI must be tested in the actual developer build.");
        string dev = AccountService.DataDirectory;
        Check(new DirectoryInfo(dev).Name == "RiotClientAutoLogin-Dev", "The developer account store must remain separate from stable.");
        Directory.CreateDirectory(dev);
        var saved = Directory.GetFiles(dev).ToDictionary(p => p, File.ReadAllBytes);
        string stable = Path.Combine(Path.GetTempPath(), "RiotAutoLogin-copy-stable-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stable);
        string source = Path.Combine(stable, "accounts.json"), target = Path.Combine(dev, "accounts.json"), key = Path.Combine(dev, "apikey.txt");
        MainWindow? window = null;
        try
        {
            var own = new Account { AccountName = "dev-login", GameName = "Dev", TagLine = "TEST", Region = "euw1", EncryptedPassword = EncryptionService.EncryptString("keep-dev-password") };
            string previous = JsonSerializer.Serialize(new[] { own }); File.WriteAllText(target, previous); File.Delete(key);
            string encrypted = EncryptionService.EncryptString("copied-password");
            string original = JsonSerializer.Serialize(new[] { new Account { AccountName = "DEV-LOGIN", EncryptedPassword = EncryptionService.EncryptString("must-not-replace-dev") }, new Account { AccountName = "stable-login", GameName = "Stable", TagLine = "TEST", Region = "eun1", EncryptedPassword = encrypted } });
            File.WriteAllText(source, original); File.WriteAllText(Path.Combine(stable, "apikey.txt"), "RGAPI-copy-fixture");
            File.SetAttributes(source, FileAttributes.ReadOnly);
            window = new MainWindow();
            ((TabControl)window.FindName("mainTabs")).SelectedItem = window.FindName("SettingsTab");
            ((ListBox)window.FindName("settingsNav")).SelectedIndex = 5;
            Check(((Button)window.FindName("btnCopyStableAccounts")).Visibility == Visibility.Visible, "The dev Settings page must expose the stable account copy control.");
            window.CopyStableAccounts(stable);
            Check(((ItemsControl)window.FindName("icLoginAccounts")).Items.Count == 2 && ((TextBlock)window.FindName("txtPreviewStatus")).Text.StartsWith("Copied 1 account"), "A successful copy must refresh account cards and report the real addition count.");
            var accounts = AccountService.LoadAccounts();
            Check(EncryptionService.DecryptString(accounts.Single(a => a.AccountName == "stable-login").EncryptedPassword) == "copied-password" && EncryptionService.DecryptString(accounts.Single(a => a.AccountName == "dev-login").EncryptedPassword) == "keep-dev-password", "The copied DPAPI credentials must work for the same Windows user, while existing dev credentials stay intact.");
            Check(accounts.Single(a => a.AccountName == "stable-login").EncryptedPassword == encrypted && File.ReadAllText(key) == "RGAPI-copy-fixture", "Copying must retain ciphertext exactly and seed only a missing dev key.");
            var backups = Directory.GetFiles(dev, "accounts.json.before-stable-copy-*.json").Where(p => !saved.ContainsKey(p)).ToArray();
            Check(backups.Length == 1 && File.ReadAllText(backups[0]) == previous, "The previous dev account file must have an exact independent backup.");
            string after = File.ReadAllText(target); File.WriteAllText(key, "keep-dev-key"); window.CopyStableAccounts(stable);
            Check(File.ReadAllText(target) == after && File.ReadAllText(key) == "keep-dev-key", "Repeating the UI copy must neither duplicate accounts nor replace the dev key.");
            File.SetAttributes(source, FileAttributes.Normal);
            File.WriteAllText(source, JsonSerializer.Serialize(new[] { new Account { AccountName = "another-login" } }));
            using (var locked = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                window.CopyStableAccounts(stable);
                Check(File.ReadAllText(target) == after && ((TextBlock)window.FindName("txtPreviewStatus")).Text.StartsWith("Accounts could not be copied"), "A locked dev destination must report failure and retain its original account file.");
            }
            File.WriteAllText(source, "broken-stable"); window.CopyStableAccounts(stable);
            Check(File.ReadAllText(target) == after && Directory.GetFiles(stable).Length == 2 && File.ReadAllText(source) == "broken-stable", "Malformed stable data must remain read-only, without recovery or migration writes.");
            File.WriteAllText(source, original);
            accounts[1].EncryptedPassword = EncryptionService.EncryptString("edited-in-dev");
            Check(AccountService.SaveAccounts(accounts) && File.ReadAllText(source) == original, "Editing and saving the copied account must never change stable credentials.");
            QuickLoginLayoutPreviewChecks.Run(window);
            Console.WriteLine("Developer account copy UI passed: real dev storage, account-card refresh, DPAPI compatibility, dev-only backup, repeat/key isolation, locked-write rollback and unchanged stable files.");
        }
        finally
        {
            window?.Close();
            foreach (string p in Directory.GetFiles(dev)) if (!saved.ContainsKey(p)) File.Delete(p);
            foreach (var pair in saved) File.WriteAllBytes(pair.Key, pair.Value);
            File.SetAttributes(source, FileAttributes.Normal); Directory.Delete(stable, true);
            AccountService.LoadAccounts();
        }
    }
}
