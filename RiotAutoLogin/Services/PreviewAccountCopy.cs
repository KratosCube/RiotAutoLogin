using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RiotAutoLogin.Services;

internal sealed record AccountCopyResult(int Added, int Kept, string? BackupPath, bool ApiKeyCopied, string? ApiKeyError);

// One-way snapshot import. Stable files are opened read-only; only independent dev
// files are created/replaced. Never load the source with AccountStore (it can write recovery/history files).
internal static class PreviewAccountCopy
{
    internal static void VerifyDirectories(string stable, string dev)
    {
        stable = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stable));
        dev = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dev));
        if (stable.Equals(dev, StringComparison.OrdinalIgnoreCase) ||
            stable.StartsWith(dev + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            dev.StartsWith(stable + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Stable and developer data folders must be separate.");
        CheckLinks(stable); CheckLinks(dev);
    }
    private static void CheckLinks(string path)
    {
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Profile copying does not follow linked files or folders.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
    private static byte[]? ReadOptional(string path)
    {
        CheckLinks(path);
        try { return File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    private static JsonElement[] Rows(byte[]? bytes)
    {
        if (bytes == null) return Array.Empty<JsonElement>();
        // Match AccountStore's BOM-aware text reader, including older UTF-16 files.
        using var reader = new StreamReader(new MemoryStream(bytes));
        string json = reader.ReadToEnd();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Object))
            throw new InvalidDataException("Accounts must be a JSON array of account objects. No accounts were changed.");
        // Validate known field types without migrating or saving the source. Raw rows
        // retain encrypted strings, legacy history and fields from newer versions.
        _ = JsonSerializer.Deserialize<List<Account>>(json) ?? throw new JsonException("Invalid account list.");
        var rows = document.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
        if (rows.Any(row => Login(row).Length == 0 && RiotId(row).Length == 0))
            throw new InvalidDataException("An account has no saved login or Riot ID. Repair the account file before copying.");
        return rows;
    }
    private static string Text(JsonElement row, string key) => row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "";
    private static string Login(JsonElement row) => Text(row, "AccountName");
    private static string RiotId(JsonElement row)
    {
        string name = Text(row, "GameName"), tag = Text(row, "TagLine");
        return name.Length == 0 || tag.Length == 0 ? "" : name + "#" + tag + "/" + RemotePlayerProfileLinks.RegionSlug(Text(row, "Region"));
    }
    internal static AccountCopyResult CopyMissing(string stable, string dev, bool copyApiKey = true)
    {
        VerifyDirectories(stable, dev);
        string source = Path.Combine(stable, "accounts.json"), target = Path.Combine(dev, "accounts.json");
        byte[]? original = ReadOptional(target);
        var existing = Rows(original);
        var incoming = Rows(ReadOptional(source));
        var logins = new HashSet<string>(existing.Select(Login).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
        var riotIds = new HashSet<string>(existing.Select(RiotId).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
        var added = new List<JsonElement>(); int kept = 0;
        foreach (var row in incoming)
        {
            string login = Login(row), riotId = RiotId(row);
            if ((login.Length > 0 && logins.Contains(login)) || (riotId.Length > 0 && riotIds.Contains(riotId))) { kept++; continue; }
            added.Add(row); if (login.Length > 0) logins.Add(login); if (riotId.Length > 0) riotIds.Add(riotId);
        }
        string? backup = null;
        if (added.Count > 0)
        {
            Directory.CreateDirectory(dev);
            string temporary = Path.Combine(dev, ".accounts-copy-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                    {
                        writer.WriteStartArray(); foreach (var row in existing.Concat(added)) row.WriteTo(writer); writer.WriteEndArray(); writer.Flush();
                    }
                    stream.Flush(true);
                }
                byte[]? current = ReadOptional(target);
                if (original == null ? current != null : current == null || !original.AsSpan().SequenceEqual(current))
                    throw new IOException("Developer accounts changed during copying. Reload accounts and try again.");
                if (original != null)
                {
                    backup = target + ".before-stable-copy-" + Guid.NewGuid().ToString("N") + ".json";
                    using var saved = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    saved.Write(original); saved.Flush(true);
                }
                File.Move(temporary, target, original != null);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        bool keyCopied = false; string? keyError = null;
        if (copyApiKey)
        {
            try { keyCopied = CopyMissingKey(stable, dev); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { keyError = "The API key could not be copied. Existing keys were kept; enter it in dev Settings or retry."; }
        }
        return new(added.Count, kept, backup, keyCopied, keyError);
    }
    private static bool CopyMissingKey(string stable, string dev)
    {
        string target = Path.Combine(dev, "apikey.txt");
        if (ReadOptional(target) != null) return false; // Even an existing empty key file is left to its owner.
        byte[]? bytes = ReadOptional(Path.Combine(stable, "apikey.txt"));
        if (bytes == null || bytes.Length == 0) return false;
        Directory.CreateDirectory(dev);
        string temporary = Path.Combine(dev, ".key-copy-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary, target); return true;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
