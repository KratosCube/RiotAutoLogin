using System.IO.Compression;
using System.Text;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

internal static class PreviewChecks
{
    internal static void CheckBuiltArchive(string archive, string source)
    {
        string destination = Path.Combine(Path.GetTempPath(), "preview-real-package-" + Guid.NewGuid().ToString("N"));
        try
        {
            PreviewPackage.Extract(archive, destination, source, default);
            Console.WriteLine("Actual developer ZIP passed the preview launcher's extraction and source checks.");
        }
        finally { if (Directory.Exists(destination)) Directory.Delete(destination, true); }
    }

    internal static void Run(string directory)
    {
        void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
        const string sha = "1234567890123456789012345678901234567890";
        GitHubRelease Release(string tag, DateTime published) => new() { TagName = tag, PublishedAt = published, Prerelease = true, Body = PreviewPackage.AnalyticsMarker + "\nSource commit: " + sha,
            Assets = new() { new() { Name = PreviewPackage.AssetName, Size = 100, Digest = "sha256:" + new string('a', 64), BrowserDownloadUrl = $"https://github.com/KratosCube/RiotAutoLogin/releases/download/{tag}/{PreviewPackage.AssetName}" } } };
        var old = Release("dev-performance-5-1", DateTime.UtcNow.AddDays(-1)); var latest = Release("dev-performance-6-1", DateTime.UtcNow);
        Check(PreviewPackage.Select(new[] { old, latest })?.Tag == latest.TagName, "Preview selector must choose the latest compatible analytics prerelease.");
        latest.Body = "Source commit: " + sha;
        Check(PreviewPackage.Select(new[] { latest }) == null, "Unrelated developer builds must never be offered as analytics previews.");
        latest.Body = PreviewPackage.AnalyticsMarker + "\nSource commit: " + sha;
        latest.Prerelease = false;
        Check(PreviewPackage.Select(new[] { latest }) == null, "Stable releases must never be treated as developer previews."); latest.Prerelease = true;
        latest.Draft = true; Check(PreviewPackage.Select(new[] { latest }) == null, "Draft previews must not be offered."); latest.Draft = false;
        latest.Assets[0].Digest = null; Check(PreviewPackage.Select(new[] { latest }) == null, "A preview requires a checksum."); latest.Assets[0].Digest = "sha256:" + new string('a', 64);
        latest.Assets[0].BrowserDownloadUrl = "https://example.com/preview.zip";
        Check(PreviewPackage.Select(new[] { latest }) == null, "Download URLs must belong to this exact repository and tag.");
        string Zip(string suffix, Action<ZipArchive> write)
        {
            string path = Path.Combine(directory, "preview-" + suffix + ".zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create); write(zip); return path;
        }
        void Entry(ZipArchive zip, string name, string content) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(content); }
        void Core(ZipArchive zip)
        {
            foreach (string name in new[] { "RiotAutoLogin.exe", "RiotAutoLogin.dll", "RiotAutoLogin.deps.json", "RiotAutoLogin.runtimeconfig.json" }) Entry(zip, name, "fixture");
            Entry(zip, "BUILD.txt", sha); Entry(zip, "locales/en_US.dll", "fixture");
        }
        void Reject(string path, string destination, string source = sha)
        {
            try { PreviewPackage.Extract(path, destination, source, default); throw new Exception("Unsafe or mismatched preview accepted."); }
            catch (InvalidDataException) { }
        }
        string good = Zip("good", Core), extracted = Path.Combine(directory, "preview-extracted");
        PreviewPackage.Extract(good, extracted, sha, default);
        Check(File.Exists(Path.Combine(extracted, "locales", "en_US.dll")), "Nested runtime dependencies must be extracted.");
        Reject(good, Path.Combine(directory, "preview-wrong-source"), new string('b', 40));
        foreach (string name in new[] { "../outside.exe", "..\\outside.exe", "C:/outside.exe", "/outside.exe", "file.exe:stream", "CON.dll", "trailing. /file.dll" })
        {
            string suffix = Guid.NewGuid().ToString("N"); string zip = Zip(suffix, z => { Core(z); Entry(z, name, "bad"); });
            Reject(zip, Path.Combine(directory, "rejected-" + suffix));
        }
        string duplicate = Zip("duplicate", z => { Core(z); Entry(z, "RIOTAUTOLOGIN.EXE", "bad"); }); Reject(duplicate, Path.Combine(directory, "duplicate"));
        string link = Zip("link", z => { Core(z); var entry = z.CreateEntry("escape.dll"); entry.ExternalAttributes = unchecked((int)0xA1FF0000); }); Reject(link, Path.Combine(directory, "symlink"));
        string stable = Path.Combine(directory, "stable-profile"), dev = Path.Combine(directory, "dev-profile"); Directory.CreateDirectory(stable);
        File.WriteAllText(Path.Combine(stable, "accounts.json"), "[{\"AccountName\":\"fixture-login\",\"EncryptedPassword\":\"protected\"}]");
        File.WriteAllText(Path.Combine(stable, "apikey.txt"), "fixture-key"); File.WriteAllText(Path.Combine(stable, "hotkey_settings.json"), "automation");
        Check(PreviewPackage.SeedProfile(stable, dev), "A new developer profile must be seeded when requested.");
        Check(File.ReadAllText(Path.Combine(dev, "apikey.txt")) == "fixture-key" && File.ReadAllText(Path.Combine(dev, "accounts.json")).Contains("protected") && !File.Exists(Path.Combine(dev, "hotkey_settings.json")), "Seeding must copy credentials intact but exclude automation preferences.");
        File.WriteAllText(Path.Combine(dev, "apikey.txt"), "existing-dev-key");
        Check(!PreviewPackage.SeedProfile(stable, dev) && File.ReadAllText(Path.Combine(dev, "apikey.txt")) == "existing-dev-key", "Existing developer data must never be overwritten.");
        Check(File.ReadAllText(Path.Combine(stable, "apikey.txt")) == "fixture-key", "Stable data must remain unchanged.");
        File.WriteAllText(Path.Combine(stable, "accounts.json"), "broken");
        try { PreviewPackage.SeedProfile(stable, dev + "-invalid"); throw new Exception("Invalid account data accepted."); } catch (System.Text.Json.JsonException) { }
        Check(!Directory.Exists(dev + "-invalid"), "A failed seed must not create a partial developer profile.");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        try { PreviewPackage.Extract(good, Path.Combine(directory, "canceled-preview"), sha, canceled.Token); throw new Exception("Canceled extraction continued."); } catch (OperationCanceledException) { }
        Console.WriteLine("Preview package checks passed: release selection, required digest/repository/source, zip traversal/duplicates/symlinks, profile isolation, failed seeding and cancellation.");
    }
}
