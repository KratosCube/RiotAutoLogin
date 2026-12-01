using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace RiotAutoLogin.Services;

internal sealed record PreviewOffer(string Tag, string Source, GitHubAsset Asset);

internal static class PreviewPackage
{
    internal const string AnalyticsMarker = "<!-- riotautologin:preview=analytics -->";
    internal const string AssetName = "RiotAutoLogin-Developer.zip";
    private static readonly Regex TagPattern = new(@"^dev-performance-\d+-\d+$", RegexOptions.CultureInvariant);
    private static readonly Regex SourcePattern = new(@"^Source commit: ([a-f0-9]{40})\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    internal static PreviewOffer? Select(IEnumerable<GitHubRelease> releases) => releases.Where(r => !r.Draft && r.Prerelease && TagPattern.IsMatch(r.TagName) && (r.Body ?? "").Contains(AnalyticsMarker, StringComparison.Ordinal))
        .OrderByDescending(r => r.PublishedAt).Select(r =>
        {
            var source = SourcePattern.Match(r.Body ?? "");
            var assets = r.Assets.Where(a => a.Name == AssetName).ToArray();
            if (!source.Success || assets.Length != 1) return null;
            var asset = assets[0];
            string expected = $"https://github.com/KratosCube/RiotAutoLogin/releases/download/{r.TagName}/{AssetName}";
            return asset.Size is > 0 and <= 512L * 1024 * 1024 && asset.BrowserDownloadUrl == expected &&
                Regex.IsMatch(asset.Digest ?? "", @"^sha256:[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant)
                ? new PreviewOffer(r.TagName, source.Groups[1].Value, asset) : null;
        }).FirstOrDefault(r => r != null);

    internal static void Extract(string zip, string destination, string source, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(zip);
        if (archive.Entries.Count > 5000 || archive.Entries.Sum(e => e.Length) > 1024L * 1024 * 1024) throw new InvalidDataException("The preview archive is too large.");
        string root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            string name = entry.FullName.Replace('\\', '/');
            bool folder = name.EndsWith('/');
            string[] parts = name.TrimEnd('/').Split('/');
            if (parts.Length == 0 || parts.Any(p => p.Length == 0 || p is "." or ".." || p.EndsWith(' ') || p.EndsWith('.') ||
                p.Any(c => c < 32) || p.IndexOfAny(new[] { ':', '<', '>', '"', '|', '?', '*', '\0' }) >= 0 ||
                Regex.IsMatch(p.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) ||
                (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000 || (entry.ExternalAttributes & 0x400) != 0 || !names.Add(name.TrimEnd('/')))
                throw new InvalidDataException("The preview contains an unsafe archive path.");
            string path = Path.GetFullPath(Path.Combine(destination, Path.Combine(parts)));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The preview archive escapes its folder.");
            if (folder) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var input = entry.Open(); using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            byte[] buffer = new byte[65536]; long copied = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested(); copied += read;
                if (copied > entry.Length) throw new InvalidDataException("The preview archive has an invalid entry size.");
                output.Write(buffer, 0, read);
            }
            if (copied != entry.Length) throw new InvalidDataException("The preview archive is incomplete.");
        }
        foreach (string required in new[] { "RiotAutoLogin.exe", "RiotAutoLogin.dll", "RiotAutoLogin.deps.json", "RiotAutoLogin.runtimeconfig.json", "BUILD.txt" })
            if (!File.Exists(Path.Combine(destination, required))) throw new InvalidDataException("The preview is missing " + required);
        if (File.ReadAllText(Path.Combine(destination, "BUILD.txt")).Trim() != source) throw new InvalidDataException("The preview source does not match the release.");
    }

    // Seed only a wholly new profile. Never merge credentials into or overwrite an existing dev profile.
    internal static bool SeedProfile(string stable, string dev)
    {
        if (Directory.Exists(dev)) return false;
        string temp = dev + ".seed-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(temp); int copied = 0;
            foreach (string name in new[] { "accounts.json", "apikey.txt" })
            {
                string path = Path.Combine(stable, name);
                if (!File.Exists(path)) continue;
                if (name == "accounts.json")
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(path));
                    if (json.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("The stable account file is invalid. No dev profile was created.");
                }
                File.Copy(path, Path.Combine(temp, name)); copied++;
            }
            if (copied == 0) return false;
            try { Directory.Move(temp, dev); }
            catch (IOException) when (Directory.Exists(dev)) { return false; }
            return true;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }
}
