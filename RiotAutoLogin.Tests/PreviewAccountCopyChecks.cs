using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.Text.Json;

internal static class PreviewAccountCopyChecks
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    internal static void Run(string root)
    {
        string stable = Path.Combine(root, "copy-source"), dev = Path.Combine(root, "copy-dev"); Directory.CreateDirectory(stable); Directory.CreateDirectory(dev);
        string source = Path.Combine(stable, "accounts.json"), target = Path.Combine(dev, "accounts.json");
        string sourceJson = """[{"AccountName":"Existing","GameName":"Changed","TagLine":"TEST","Region":"euw1","EncryptedPassword":"stable-secret"},{"AccountName":"New","GameName":"Player","TagLine":"TEST","Region":"eun1","EncryptedPassword":"encrypted+/==","AnnualCs":{"Matches":{"saved":{}}},"FutureField":{"value":7}},{"AccountName":" NEW ","EncryptedPassword":"duplicate"}]""";
        File.WriteAllText(source, sourceJson); File.WriteAllText(Path.Combine(stable, "apikey.txt"), "source-fixture-key");
        File.WriteAllText(Path.Combine(stable, "hotkey_settings.json"), "source-automation");
        File.WriteAllText(Path.Combine(dev, "hotkey_settings.json"), "dev-automation");
        string previous = """[{"AccountName":"existing","GameName":"Own","TagLine":"TEST","Region":"euw1","EncryptedPassword":"keep-dev","Wins":12}]""";
        File.WriteAllText(target, previous);
        var names = Directory.GetFiles(stable).Order().ToArray(); var snapshot = names.ToDictionary(n => n, File.ReadAllBytes); var times = names.ToDictionary(n => n, File.GetLastWriteTimeUtc);
        var result = PreviewAccountCopy.CopyMissing(stable, dev);
        Check(result.Added == 1 && result.Kept == 2 && result.ApiKeyCopied && result.ApiKeyError == null, "Missing accounts and key must copy once while duplicate logins keep dev credentials.");
        Check(result.BackupPath != null && File.ReadAllText(result.BackupPath) == previous, "Replacing a dev account list must preserve its exact previous bytes in a dev-only backup.");
        using (var json = JsonDocument.Parse(File.ReadAllText(target)))
        {
            Check(json.RootElement.GetArrayLength() == 2 && json.RootElement[0].GetProperty("EncryptedPassword").GetString() == "keep-dev" && json.RootElement[0].GetProperty("Wins").GetInt32() == 12, "Existing dev passwords and statistics must win over stable rows.");
            Check(json.RootElement[1].GetProperty("EncryptedPassword").GetString() == "encrypted+/==" && json.RootElement[1].GetProperty("FutureField").GetProperty("value").GetInt32() == 7 && json.RootElement[1].TryGetProperty("AnnualCs", out _), "Encrypted values, unknown fields and legacy history must survive the raw snapshot copy.");
        }
        Check(File.ReadAllText(Path.Combine(dev, "hotkey_settings.json")) == "dev-automation", "Account copying must not import automation settings.");
        File.WriteAllText(Path.Combine(dev, "apikey.txt"), "keep-dev-key");
        string after = File.ReadAllText(target); int files = Directory.GetFiles(dev).Length;
        result = PreviewAccountCopy.CopyMissing(stable, dev);
        Check(result.Added == 0 && !result.ApiKeyCopied && result.BackupPath == null && File.ReadAllText(target) == after && Directory.GetFiles(dev).Length == files && File.ReadAllText(Path.Combine(dev, "apikey.txt")) == "keep-dev-key", "Repeated copy must be idempotent and preserve an existing developer key.");
        Check(Directory.GetFiles(stable).Order().SequenceEqual(names) && snapshot.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)) && times.All(p => File.GetLastWriteTimeUtc(p.Key) == p.Value), "Every stable file must retain its exact contents and modification time, with no migration/recovery writes.");
        // Changing and saving the independent copy cannot update the source.
        var store = new AccountStore(target); var accounts = store.Load(); accounts[1].EncryptedPassword = "changed-in-dev";
        Check(store.Save(accounts) && File.ReadAllText(source) == sourceJson, "Subsequent developer saves must remain isolated from stable.");
        string settingsOnly = Path.Combine(root, "settings-only-dev"); Directory.CreateDirectory(settingsOnly); File.WriteAllText(Path.Combine(settingsOnly, "settings.txt"), "keep");
        Check(PreviewPackage.SeedProfile(stable, settingsOnly) && new AccountStore(Path.Combine(settingsOnly, "accounts.json")).Load().Count == 2, "An already-created dev settings folder must no longer prevent first account copying.");
        string empty = Path.Combine(root, "empty-dev"); Directory.CreateDirectory(empty); File.WriteAllText(Path.Combine(empty, "accounts.json"), "[]");
        Check(PreviewAccountCopy.CopyMissing(stable, empty).Added == 2, "A valid empty dev account file must accept the requested stable copy.");
        foreach (var encoding in new System.Text.Encoding[] { new System.Text.UTF8Encoding(true), System.Text.Encoding.Unicode })
        {
            File.WriteAllText(source, sourceJson, encoding); byte[] encoded = File.ReadAllBytes(source);
            string encodedDev = Path.Combine(root, "encoded-dev-" + Guid.NewGuid().ToString("N"));
            Check(PreviewAccountCopy.CopyMissing(stable, encodedDev).Added == 2 && File.ReadAllBytes(source).SequenceEqual(encoded), "BOM-encoded account files accepted by normal account loading must copy without changing the source encoding or bytes.");
        }
        File.WriteAllText(source, sourceJson);
        // Same Riot ID under another login is also a duplicate; platform aliases are equivalent.
        File.WriteAllText(source, """[{"AccountName":"different-login","GameName":"Player","TagLine":"test","Region":"EUNE"}]""");
        Check(PreviewAccountCopy.CopyMissing(stable, dev).Added == 0, "Known Riot identities must deduplicate case and region aliases without replacing saved credentials.");
        foreach (string invalid in new[] { "broken", "null", "{}", "[null]", "[{}]", "[{\"AccountName\":12}]" })
        {
            File.WriteAllText(source, invalid); after = File.ReadAllText(target); files = Directory.GetFiles(dev).Length;
            try { PreviewAccountCopy.CopyMissing(stable, dev); throw new Exception("Malformed source accepted."); } catch (Exception ex) when (ex is JsonException or InvalidDataException) { }
            Check(File.ReadAllText(source) == invalid && File.ReadAllText(target) == after && Directory.GetFiles(dev).Length == files, "A damaged source must not modify either profile or create a recovery file in stable.");
        }
        File.WriteAllText(source, sourceJson); File.WriteAllText(target, "broken-dev");
        try { PreviewAccountCopy.CopyMissing(stable, dev); throw new Exception("Malformed destination accepted."); } catch (JsonException) { }
        Check(File.ReadAllText(target) == "broken-dev", "A damaged dev account file must require repair instead of being replaced with a stable copy.");
        foreach (string destination in new[] { stable, Path.Combine(stable, "nested"), root })
        {
            try { PreviewAccountCopy.CopyMissing(stable, destination); throw new Exception("Aliased/overlapping directories accepted."); } catch (IOException) { }
        }
        // A missing source leaves a populated dev profile alone.
        File.WriteAllText(target, previous);
        result = PreviewAccountCopy.CopyMissing(Path.Combine(root, "absent-stable"), dev);
        Check(result.Added == 0 && File.ReadAllText(target) == previous, "Missing stable data must not clear developer accounts.");
        string linked = Path.Combine(root, "linked-dev");
        bool linkCreated = false;
        try { Directory.CreateSymbolicLink(linked, stable); linkCreated = true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException) { }
        if (linkCreated)
        {
            try { PreviewAccountCopy.CopyMissing(stable, linked); throw new Exception("A linked destination was accepted."); } catch (IOException) { }
            Directory.Delete(linked);
        }
        Console.WriteLine("Stable-to-dev account copy checks passed: existing/empty folders, raw credential/history preservation, backup, deduplication, repeat copies, key isolation, malformed data and separate subsequent saves.");
    }
}
