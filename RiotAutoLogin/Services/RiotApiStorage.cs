using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

// Successful public responses only. No API credentials are written to disk.
internal sealed class RiotResponseCache(string directory)
{
    private int _writes;
    private string PathFor(Uri uri) => Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri))) + ".json");
    internal static TimeSpan Lifetime(Uri uri)
    {
        string path = uri.AbsolutePath;
        if (path.StartsWith("/lol/match/v5/matches/", StringComparison.Ordinal) && !path.Contains("/by-puuid/")) return TimeSpan.FromDays(365);
        if (path.StartsWith("/riot/account/v1/accounts/", StringComparison.Ordinal)) return TimeSpan.FromHours(6);
        if (path.Contains("/by-puuid/") && path.EndsWith("/ids", StringComparison.Ordinal)) return TimeSpan.FromMinutes(2);
        if (path.StartsWith("/lol/league/", StringComparison.Ordinal)) return TimeSpan.FromMinutes(2);
        return TimeSpan.Zero;
    }
    internal JsonElement? Read(Uri uri, DateTimeOffset now)
    {
        if (Lifetime(uri) == TimeSpan.Zero) return null;
        string path = PathFor(uri);
        try
        {
            if (!File.Exists(path) || now.UtcDateTime - File.GetLastWriteTimeUtc(path) > Lifetime(uri)) return null;
            using var json = JsonDocument.Parse(File.ReadAllText(path)); return json.RootElement.Clone();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    internal void Save(Uri uri, JsonElement value)
    {
        if (Lifetime(uri) == TimeSpan.Zero) return;
        string path = PathFor(uri), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temp, value.GetRawText()); File.Move(temp, path, true);
            if (++_writes % 20 == 0)
            {
                long retained = 0; int count = 0;
                foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc))
                { retained += file.Length; if (++count > 2000 || retained > 128L * 1024 * 1024) file.Delete(); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}

// One conservative budget across stable/dev processes and all hosts for a key.
// Never holds a file lease while sleeping or doing HTTP.
internal sealed class RiotProcessBudget(string directory)
{
    private sealed class State
    {
        public State() { }
        public List<DateTimeOffset> Calls { get; set; } = new();
        public DateTimeOffset Resume { get; set; }
    }
    private async Task<FileStream> OpenAsync(string keyId, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(directory, keyId + ".json"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33) { await Task.Delay(50, token).ConfigureAwait(false); }
        }
    }
    private static State Read(FileStream stream, DateTimeOffset now)
    {
        if (stream.Length == 0) return new();
        try { var state = JsonSerializer.Deserialize<State>(stream); return state?.Calls != null ? state : new State { Resume = now.AddSeconds(121) }; }
        catch (JsonException) { return new() { Resume = now.AddSeconds(121) }; }
    }
    private static void Write(FileStream stream, State state)
    {
        stream.Position = 0; JsonSerializer.Serialize(stream, state); stream.SetLength(stream.Position); stream.Flush(true);
    }
    internal async Task<TimeSpan> ReserveAsync(string keyId, DateTimeOffset now, CancellationToken token)
    {
        using var file = await OpenAsync(keyId, token).ConfigureAwait(false);
        var state = Read(file, now);
        state.Calls.RemoveAll(t => now - t >= TimeSpan.FromSeconds(121));
        DateTimeOffset resume = state.Resume;
        if (state.Calls.Count >= 90) resume = Max(resume, state.Calls.Min().AddSeconds(121));
        var shortCalls = state.Calls.Where(t => now - t < TimeSpan.FromSeconds(1.1)).ToArray();
        if (shortCalls.Length >= 15) resume = Max(resume, shortCalls.Min().AddSeconds(1.1));
        if (resume <= now) state.Calls.Add(now);
        Write(file, state);
        return resume > now ? resume - now : TimeSpan.Zero;
    }
    internal async Task PauseAsync(string keyId, DateTimeOffset until, CancellationToken token)
    {
        using var file = await OpenAsync(keyId, token).ConfigureAwait(false);
        var state = Read(file, DateTimeOffset.UtcNow); state.Resume = Max(state.Resume, until); Write(file, state);
    }
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
