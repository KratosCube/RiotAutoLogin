using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.Text.Json;

internal static class MaintenanceChecks
{
    internal static async Task Run()
    {
        void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
        string directory = Path.Combine(Path.GetTempPath(), "riot-maintenance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "accounts.json");
            var store = new AccountStore(path);
            var account = new Account { AccountName = "original", GameName = "Player", TagLine = "TEST", Region = "eun1", EncryptedPassword = "opaque-password" };
            Check(!store.Save(new()), "An account store cannot overwrite an unread file.");
            Check(store.Load().Count == 0 && store.CanSave, "First-run storage must allow adding an account.");
            Check(store.Save(new() { account }), "An account can be saved on first run.");
            string original = File.ReadAllText(path);
            Check(store.Load().Single().EncryptedPassword == account.EncryptedPassword, "Account credentials survive storage round-trip.");
            Directory.CreateDirectory(path + ".tmp");
            Check(!store.Save(new()) && store.Error != null && File.ReadAllText(path) == original,
                "A failed account save must report failure and preserve the original file.");
            Directory.Delete(path + ".tmp");
            Check(store.Save(new() { account }) && store.Error == null, "A save can be retried after the storage problem is fixed.");
            foreach (string invalid in new[] { "{broken", "null", "[null]", "{}" })
            {
                File.WriteAllText(path, invalid);
                Check(store.Load().Count == 0 && !store.CanSave && store.Error != null, "Malformed accounts must enter recovery mode.");
                Check(store.RecoveryPath != null && File.ReadAllText(store.RecoveryPath) == invalid, "Malformed data must have a faithful recovery copy.");
                Check(!store.Save(new()) && File.ReadAllText(path) == invalid, "Automatic refresh cannot replace malformed data with an empty array.");
            }
            File.WriteAllText(path, original);
            Check(store.Load().Count == 1 && store.CanSave && store.Error == null, "Restoring the file and reloading leaves recovery mode.");
            var migration = new AccountStore(path, preserveHistory: _ => false);
            Check(migration.Load().Count == 0 && !migration.CanSave && !migration.Save(new()) && File.ReadAllText(path) == original,
                "A failed history migration must block account overwrites.");
            if (OperatingSystem.IsWindows())
            {
                using (var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Check(store.Load().Count == 0 && !store.CanSave && !store.Save(new()), "A locked account file is a read failure, not first run.");
                }
                Check(store.Load().Count == 1 && store.CanSave, "The original accounts reload after unlocking the file.");
            }

            string keyPath = Path.Combine(directory, "apikey.txt");
            const string key = "RGAPI-original-test-key";
            Check(ApiKeyManager.SaveApiKey(key, keyPath), "A real replacement key can be saved.");
            foreach (string invalid in new[] { "", "  ", "••••••••••••••••••••-key", " ••••test " })
                Check(!ApiKeyManager.SaveApiKey(invalid, keyPath) && File.ReadAllText(keyPath) == key,
                    "Empty or masked API input must never overwrite the saved key.");
            Directory.CreateDirectory(keyPath + ".tmp");
            Check(!ApiKeyManager.SaveApiKey("replacement", keyPath) && File.ReadAllText(keyPath) == key,
                "A failed key write must preserve the existing key.");
            Directory.Delete(keyPath + ".tmp");
            Check(ApiKeyManager.SaveApiKey("  RGAPI-new-key  ", keyPath) && File.ReadAllText(keyPath) == "RGAPI-new-key",
                "An explicitly entered replacement key is trimmed and saved.");

            foreach (bool instant in new[] { false, true })
            {
                var settings = new AutoPickSettings { PickChampionId = 1, SecondaryChampionId = 2, PickHoverDelayMs = 0, PickLockDelayMs = 10, InstantLock = instant };
                var calls = new List<(int Id, string Action, bool Complete)>();
                bool Pick(int id, string action, bool complete) { calls.Add((id, action, complete)); return id == 2; }
                Check(await AutoPickService.PickAsync(settings, "action-7", Pick, CancellationToken.None, (_, _) => Task.CompletedTask), "Secondary pick must succeed.");
                Check(calls.SequenceEqual(new[] { (1, "action-7", false), (2, "action-7", false), (2, "action-7", true) }),
                    "Instant and delayed lock-in must use the successful secondary hover, never the rejected primary.");
                calls.Clear();
                Check(!await AutoPickService.PickAsync(settings, "action-7", (id, action, complete) => { calls.Add((id, action, complete)); return false; }, CancellationToken.None),
                    "Failed hovers must report failure so the monitor can retry.");
                Check(calls.Count == 2 && calls.All(c => !c.Complete), "No lock request may follow two failed hovers.");
            }
            var primary = new AutoPickSettings { PickChampionId = 1, SecondaryChampionId = 2, PickHoverDelayMs = 0, PickLockDelayMs = 0, InstantLock = true };
            var primaryCalls = new List<(int, bool)>();
            Check(await AutoPickService.PickAsync(primary, "9", (id, _, complete) => { primaryCalls.Add((id, complete)); return true; }, CancellationToken.None) &&
                primaryCalls.SequenceEqual(new[] { (1, false), (1, true) }), "A successful primary hover must lock the primary without trying secondary.");
            Check(!await AutoPickService.PickAsync(primary, "9", (_, _, complete) => !complete, CancellationToken.None), "An unconfirmed lock must be retryable.");
            primary.InstantLock = false; primary.PickLockDelayMs = 1;
            using var cancel = new CancellationTokenSource();
            bool lockedAfterStop = false;
            try
            {
                await AutoPickService.PickAsync(primary, "9", (_, _, complete) => { lockedAfterStop |= complete; return true; }, cancel.Token,
                    (_, _) => { cancel.Cancel(); return Task.CompletedTask; });
                throw new Exception("Stopping auto-pick did not cancel the delayed lock.");
            }
            catch (OperationCanceledException) { Check(!lockedAfterStop, "Stopping auto-pick must prevent lock-in after the delay."); }
            Console.WriteLine("Account recovery, failed writes, API-key replacement and primary/secondary auto-pick regressions passed.");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
