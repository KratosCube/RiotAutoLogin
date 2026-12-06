using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private sealed record Envelope(long Start,long End,double Duration,JsonElement[] Stats,ReplayDecoderProfile Profile);
    private static Envelope ReadEnvelope(BinaryReader reader,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();var stream=reader.BaseStream;
        Check(stream.Length>=275&&stream.Length<=256L*1024*1024,"Unsupported replay size.");
        Check(reader.ReadBytes(6).SequenceEqual(new byte[]{82,73,79,84,2,0}),"This replay format is not supported. Choose a complete ROFL2 replay from League "+Build+".");
        var fingerprint=reader.ReadBytes(8);
        int length=reader.ReadByte();var buildBytes=reader.ReadBytes(length);
        Check(length>0&&buildBytes.Length==length&&buildBytes.All(b=>b is >=48 and <=57 or 46),"The replay header is incomplete or invalid. Try downloading the replay again.");
        string actualBuild=Encoding.ASCII.GetString(buildBytes);
        var profile=ReplayDecoderProfiles.Resolve(actualBuild,fingerprint);
        long start=stream.Position;stream.Position=stream.Length-4;int metaSize=reader.ReadInt32();
        long end=stream.Length-4-metaSize-256;Check(metaSize>0&&metaSize<=4*1024*1024&&end>=start,"Invalid replay metadata.");
        stream.Position=end+256;
        using var metadata=JsonDocument.Parse(reader.ReadBytes(metaSize));var root=metadata.RootElement;
        using var statsDoc=JsonDocument.Parse(root.GetProperty("statsJson").GetString()??"[]");
        var stats=statsDoc.RootElement.EnumerateArray().Select(s=>s.Clone()).ToArray();
        double duration=Number(root,"gameLength")/1000.0;
        Check(stats.Length==10&&duration>0&&duration<=10800,"Unsupported match format.");
        Check(stats.All(s=>Number(s,"TEAM") is 100 or 200&&!string.IsNullOrWhiteSpace(Text(s,"SKIN")))&&stats.Count(s=>Number(s,"TEAM")==100)==5,"Unsupported roster.");
        return new(start,end,duration,stats,profile);
    }
    // Inspect only the bounded header/footer. No account identity, date, queue,
    // map ID or "own player" is invented when the replay does not contain it.
    internal static PerformanceMatch Inspect(string file,CancellationToken cancel)
    {
        using var stream=File.OpenRead(file);using var reader=new BinaryReader(stream,Encoding.UTF8,true);
        var envelope=ReadEnvelope(reader,cancel);
        string stem=System.IO.Path.GetFileNameWithoutExtension(file).Replace('-','_');
        return new PerformanceMatch
        {
            Id=ReplayMapFiles.HasMatchName(stem)?stem.ToUpperInvariant():"",
            Seconds=(int)envelope.Duration,Patch=envelope.Profile.Build,Map=null,OwnId=0,
            Players=envelope.Stats.Select((s,i)=>new PerformancePlayer{Id=i+1,Champion=Text(s,"SKIN"),Team=Number(s,"TEAM"),Role=Text(s,"TEAM_POSITION")}).ToList()
        };
    }
    internal static (int Checked, int Matched) VerifyFinalInventory(string file, Match decoded)
    {
        using var stream = File.OpenRead(file);
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        var stats = ReadEnvelope(reader, default).Stats;
        int compared = 0, matched = 0;
        for (int i = 0; i < decoded.Players.Length; i++)
        {
            var actual = ReconstructInventory(decoded.Players[i], decoded.Duration);
            for (int slot = 0; slot < 7; slot++)
            {
                int expected = Number(stats[i], $"ITEM{slot}");
                if (expected < 0) continue;
                compared++;
                if (actual[slot] == expected) matched++;
            }
        }
        return (compared, matched);
    }
}
