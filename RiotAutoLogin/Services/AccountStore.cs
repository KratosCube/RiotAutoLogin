using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace RiotAutoLogin.Services;

// A failed read must never turn a damaged or temporarily locked file into an empty save.
internal sealed class AccountStore(string path, JsonTypeInfo<List<Account>>? metadata = null,
    Func<string, bool>? preserveHistory = null)
{
    private readonly object _gate = new();
    public bool CanSave { get; private set; }
    public string? Error { get; private set; }
    public string? RecoveryPath { get; private set; }
    public string DirectoryPath => Path.GetDirectoryName(Path.GetFullPath(path))!;

    public List<Account> Load()
    {
        lock (_gate)
        {
            CanSave = false;
            Error = RecoveryPath = null;
            try
            {
                if (!File.Exists(path))
                {
                    // File.Exists also returns false for inaccessible paths and directories.
                    // Opening below distinguishes those failures from a genuinely missing file.
                    using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                string json = File.ReadAllText(path);
                var accounts = (metadata == null ? JsonSerializer.Deserialize<List<Account>>(json) :
                    JsonSerializer.Deserialize(json, metadata)) ?? throw new JsonException("Expected an account array, not null.");
                foreach (var account in accounts)
                {
                    if (account == null) throw new JsonException("An account entry is null.");
                    account.MigrateLegacyRank();
                }
                if (preserveHistory != null && !preserveHistory(json))
                    throw new IOException("The existing match history could not be preserved.");
                CanSave = true;
                return accounts;
            }
            catch (FileNotFoundException) { CanSave = true; return new(); }
            catch (DirectoryNotFoundException) { CanSave = true; return new(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                Error = "Accounts could not be loaded. The original file has been kept and saving is disabled. " + ex.Message;
                if (ex is JsonException)
                {
                    try
                    {
                        RecoveryPath = path + ".recovery-" + Guid.NewGuid().ToString("N") + ".json";
                        File.Copy(path, RecoveryPath, overwrite: false);
                    }
                    catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException)
                    { RecoveryPath = null; }
                }
                return new();
            }
        }
    }

    public bool Save(List<Account> accounts)
    {
        lock (_gate)
        {
            if (!CanSave) return false;
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                string json = metadata == null ? JsonSerializer.Serialize(accounts) : JsonSerializer.Serialize(accounts, metadata);
                File.WriteAllText(temporary, json);
                File.Move(temporary, path, overwrite: true);
                Error = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                Error = "Accounts could not be saved. Your previous account file is unchanged. " + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
