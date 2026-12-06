using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static class ReplayMapCache
{
    // Bump when decoding, coordinate profile or serialized semantics change.
    private static readonly string Schema = "replay-map-v2|"+string.Join(";",ReplayDecoderProfiles.Supported.Select(p=>p.Build+":"+p.Protocol+":"+p.CacheRevision));
    private const int MaxJson = 128 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, MaxDepth = 32 };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    internal static async Task<ReplayMapReader.Match> LoadAsync(string file, PerformanceMatch match, CancellationToken token, string? directory = null)
    {
        // Bound simultaneous decompressions across windows on smaller PCs.
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(() => Load(file, match, token, directory), token).ConfigureAwait(false); }
        finally { Gate.Release(); }
    }
    private static ReplayMapReader.Match Load(string file, PerformanceMatch match, CancellationToken token, string? directory)
    {
        using var source = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length < 275 || source.Length > 256L * 1024 * 1024) throw new InvalidDataException("Unsupported replay size.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024]; int count;
        while ((count = source.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, count); }
        // A renamed replay still needs the file-name identity check on a hit.
        string stem = Path.GetFileNameWithoutExtension(file).Replace('-', '_');
        if (ReplayMapFiles.HasMatchName(stem) && !string.Equals(stem, match.Id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The replay belongs to a different match. Expected replay: "+match.Id.Replace('_','-')+".rofl. Open the corresponding match in Analytics, or choose this game's replay.");
        string scope = Schema + "|" + match.Patch + "|" + Convert.ToHexString(hash.GetHashAndReset()) + "|" + match.Id + "|" + match.Map + "|" + match.Seconds + "|" +
            string.Join(";", match.Players.Select(p => p.Team + ":" + ReplayMapReader.NameKey(p.Champion)).OrderBy(p => p, StringComparer.Ordinal));
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)));
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), BuildChannel.DataDirectoryName, "ReplayMaps");
        string path = Path.Combine(directory, key + ".json.gz");
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length <= 64L * 1024 * 1024)
            {
                using var input = File.OpenRead(path); using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var bytes = new MemoryStream();
                while ((count = gzip.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (bytes.Length + count > MaxJson) throw new InvalidDataException("Replay cache too large.");
                    bytes.Write(buffer, 0, count);
                }
                var saved = JsonSerializer.Deserialize<ReplayMapReader.Match>(bytes.GetBuffer().AsSpan(0, (int)bytes.Length), Json);
                if (saved != null && Valid(saved, match)) return saved;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException) { }
        token.ThrowIfCancellationRequested();
        // Holding the source open denies writes while the reader opens it too.
        var decoded = ReplayMapReader.Read(file, match, token);
        token.ThrowIfCancellationRequested();
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            using (var output = File.Create(temp))
            using (var gzip = new GZipStream(output, CompressionLevel.Fastest))
            using (var bounded = new BoundedWriter(gzip)) JsonSerializer.Serialize(bounded, decoded, Json);
            if (new FileInfo(temp).Length > 64L * 1024 * 1024) throw new InvalidDataException("Replay cache too large.");
            File.Move(temp, path, true);
            // Keep at most eight decoded matches; ROFL inputs are never modified.
            foreach (var old in new DirectoryInfo(directory).EnumerateFiles("*.json.gz").OrderByDescending(f => f.LastWriteTimeUtc).Skip(8)) old.Delete();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        finally { try { File.Delete(temp); } catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { } }
        return decoded;
    }
    private static bool Valid(ReplayMapReader.Match d, PerformanceMatch match) =>
        double.IsFinite(d.Duration) && d.Duration > 0 && d.Duration <= 10800 && Math.Abs(d.Duration - match.Seconds) <= 15 &&
        d.Players is { Length: 10 } && match.Players.Count == 10 && d.Players.All(p => p != null && !string.IsNullOrEmpty(p.Champion) &&
            match.Players.Count(q => q.Team == p.Team && ReplayMapReader.NameKey(q.Champion) == ReplayMapReader.NameKey(p.Champion)) == 1 && p.Samples is { Count: > 0 and <= 4000000 } &&
            ValidVisibility(p.EnemyVisibility, 0, d.Duration) && ValidInventory(p.InventoryItems, d.Duration) &&
            ValidInventoryEvents(p.InventoryEvents, d.Duration) &&
            p.Samples.All(s => s != null && double.IsFinite(s.Time) && s.Time >= 0 && double.IsFinite(s.Speed) && s.Speed >= 0 && s.Speed <= 3000 && s.Path is { Length: > 0 and <= 64 } && s.Path.All(q => q.Valid)) &&
            p.Samples.Zip(p.Samples.Skip(1), (a,b) => a.Time <= b.Time).All(b => b)) &&
        d.Wards != null && d.Camps != null && d.Attachments != null && d.ChampionStates != null &&
        d.StructureSites is { Count: <= 26 } &&
        d.StructureSites.Select(site => site.Entity).Distinct().Count() == d.StructureSites.Count &&
        d.StructureSites.All(site => site.Team is 100 or 200 && site.Point.Valid &&
            (site.Kind == ReplayStructureKind.Nexus ? ReplayMapReader.IsStructureGeometryAddress(site.Entity) :
                ReplayMapReader.IsStaticStructureAddress(site.Entity) &&
                site.Kind is ReplayStructureKind.OuterTurret or ReplayStructureKind.InnerTurret or
                    ReplayStructureKind.BaseTurret or ReplayStructureKind.NexusTurret or ReplayStructureKind.FountainTurret)) &&
        d.DamageObservations is { Count: <= 4000000 } && d.DamageObservations.All(hit =>
            hit.Attacker is >= 0 and < 10 && double.IsFinite(hit.Time) && hit.Time >= 0 && hit.Time <= d.Duration &&
            (ReplayMapReader.IsPlayer(hit.TargetEntity)
                ? d.Players[ReplayMapReader.Index(hit.TargetEntity)].Team != d.Players[hit.Attacker].Team
                : ReplayMapReader.IsStaticStructureAddress(hit.TargetEntity))) &&
        d.TurretPlating is { Count: <= 108 } && d.TurretPlating.All(plate =>
            ReplayMapReader.IsStaticStructureAddress(plate.Entity) && plate.Team is 100 or 200 &&
            double.IsFinite(plate.Time) && plate.Time >= 0 && plate.Time <= d.Duration &&
            plate.DestroyedPlates is >= 0 and <= 5 && (plate.DestroyedPlates > 0 || plate.Time == 0)) &&
        d.StructureDestructions != null && d.StructureDestructions.All(e =>
            ReplayMapReader.IsStaticStructureAddress(e.Entity) && Enum.IsDefined(e.Kind) &&
            e.Team is 100 or 200 && double.IsFinite(e.Time) && e.Time >= 0 && e.Time <= d.Duration) &&
        d.ChampionStates.All(e=>e!=null&&e.Player>=0&&e.Player<10&&double.IsFinite(e.Time)&&e.Time>=0&&e.Time<=d.Duration&&
            (e.End==null||double.IsFinite(e.End.Value)&&e.End>=e.Time)&&Enum.IsDefined(e.Kind)&&Enum.IsDefined(e.Source)&&Enum.IsDefined(e.Evidence) &&
            (e.ChannelEnd == null || e.Kind == ReplayChampionStatusKind.Teleport &&
                double.IsFinite(e.ChannelEnd.Value) && e.ChannelEnd > e.Time && e.ChannelEnd < e.End) &&
            (e.Killer == null || e.Kind == ReplayChampionStatusKind.Death && e.Killer is >= 0 and < 10 &&
                d.Players[e.Killer.Value].Team != d.Players[e.Player].Team)) &&
        d.Wards.All(w => w != null && w.Owner >= 0 && w.Owner < 10 && w.Point.Valid && double.IsFinite(w.Start) && w.Start >= 0 &&
            (w.End == null || double.IsFinite(w.End.Value) && w.End > w.Start) &&
            ValidVisibility(w.EnemyVisibility, w.Start, w.End ?? d.Duration) && w.Snapshots != null && w.Snapshots.All(s => s != null && s.Path is {Length: > 0 and <= 64} && s.Path.All(p => p.Valid) && double.IsFinite(s.Time))) &&
        d.Camps.All(c => c != null && !string.IsNullOrEmpty(c.Name) && c.Point.Valid && double.IsFinite(c.Start) && (c.End == null || double.IsFinite(c.End.Value) && c.End > c.Start)) &&
        d.Attachments.All(a => a != null && a.Player >= 0 && a.Player < 10 && a.Host >= 0 && a.Host < 10 && a.Host != a.Player && d.Players[a.Player].Team == d.Players[a.Host].Team && double.IsFinite(a.Start) && double.IsFinite(a.End) && double.IsFinite(a.HostUntil) && a.Start < a.End && a.HostUntil >= a.Start && a.HostUntil <= a.End);
    private sealed class BoundedWriter(Stream target) : Stream
    {
        private long written;
        public override bool CanRead=>false;
        public override bool CanSeek=>false;
        public override bool CanWrite=>true;
        public override long Length=>written;
        public override long Position {get=>written;set=>throw new NotSupportedException();}
        public override void Flush()=>target.Flush();
        public override void Write(byte[] buffer,int offset,int count)=>Write(buffer.AsSpan(offset,count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if(written+buffer.Length>MaxJson)throw new InvalidDataException("Replay cache too large.");
            target.Write(buffer);written+=buffer.Length;
        }
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
    }

    private static bool ValidVisibility(ReplayVisibilityChange[]? changes, double start, double end)
    {
        if (changes == null || changes.Length > 4_000_000) return false;
        for (int i = 0; i < changes.Length; i++)
        {
            var change = changes[i];
            if (!double.IsFinite(change.Time) || change.Time < start || change.Time > end) return false;
            if (i > 0 && (changes[i - 1].Time > change.Time || changes[i - 1].Visible == change.Visible))
                return false;
        }
        return true;
    }
    private static bool ValidInventory(ReplayItemObservation[]? items, double duration)
    {
        if (items == null || items.Length > 4_000_000) return false;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (!double.IsFinite(item.Time) || item.Time < 0 || item.Time > duration ||
                item.ItemId is < 128 or > 16383 ||
                item.Slot is < 0 or > 8 || !ValidItemValue(item.ReportedGoldValue) ||
                (i > 0 && item.Time < items[i - 1].Time))
                return false;
        }
        return true;
    }
    private static bool ValidItemValue(double? value) =>
        value is null || (double.IsFinite(value.Value) && value is >= 0 and <= 100_000);

    private static bool ValidInventoryEvents(ReplayInventoryEvent[]? events, double duration)
    {
        if (events == null || events.Length > 4_000_000) return false;
        for (int i = 0; i < events.Length; i++)
        {
            var e = events[i];
            if (!double.IsFinite(e.Time) || e.Time < 0 || e.Time > duration ||
                (i > 0 && e.Time < events[i - 1].Time) || e.Slot is < 0 or > 8 ||
                !ValidItemValue(e.ReportedGoldValue) ||
                (e.Kind != ReplayInventoryEventKind.Set && e.ReportedGoldValue != null))
                return false;

            bool valid = e.Kind switch
            {
                ReplayInventoryEventKind.Set => e.ItemId is >= 128 and <= 16383 &&
                    e.OtherSlot == null && e.Items == null,
                ReplayInventoryEventKind.Clear => e.Slot != null &&
                    e.ItemId == null && e.OtherSlot == null && e.Items == null,
                ReplayInventoryEventKind.Swap => e.Slot != null && e.OtherSlot is >= 0 and <= 8 &&
                    e.Slot != e.OtherSlot && e.ItemId == null && e.Items == null,
                ReplayInventoryEventKind.Snapshot => e.Slot == null && e.ItemId == null && e.OtherSlot == null &&
                    e.Items is { Length: 9 } && e.Items.All(id => id is 0 or (>= 128 and <= 16383)),
                _ => false
            };
            if (!valid) return false;
        }
        return true;
    }
}
