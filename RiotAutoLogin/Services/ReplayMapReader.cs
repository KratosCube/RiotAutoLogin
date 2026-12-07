using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using RiotAutoLogin.Models;
using ZstdSharp;

namespace RiotAutoLogin.Services;

// Offline, build-bound ROFL2 reader. No client access, account data or replay is sent anywhere.
// Research used two matches of this build; native parity still needs those local files.
// Synthetic native regressions cover the transport and supported joins. Unknown versions fail closed.
internal static partial class ReplayMapReader
{
    internal const string Build = "16.23.841.8428";
    private const uint First = 0x40000151;
    private static readonly byte[] Codec = Convert.FromHexString("40d32e90b193f0dac073a303ad7f70b70bf61b41e81a69efce27be51a63e593c02a0098b6e28ff168c99bf144f7c0558534bd134abd629d204746254b6104c2560d58ab2fb971287aa2cb9c6df3bc2f8f72d819ddefd529ae22061c4d7916fa95dcb82d45ccc640e33ebae89dc39f4b8d001965595082b0c7257f580c85ebb0de0751f2a8449796cb588a56d6694e41ee76a262f36e6e57d3f5668b08d1342bc24788e189c4d00cf154e6344b377f9e3ca223546baf165a16b111c31f221ed7eee7638a8e92343af3adbfa5aecfeac71ea7a0a8fbd489f4aa2b4675f06fc5b3245cd831d8598f3c717477b869207c1303d9e50dde10f9ba737d819d9c3c9c5a4");
    private static readonly byte[] CampSignature = Convert.FromHexString("322119a9093c955221ca9f523cc1b7f43cc61fcac6");
    private static readonly byte[] AlternateCamp = Convert.FromHexString("cd9b9cb2eddd8e7dc15a4de6");
    private static readonly byte[] AttachTail = Convert.FromHexString("c514ae726444279e6e");
    private const int ChunkLimit = 8 * 1024 * 1024;
    internal readonly record struct Position(double X, double Z)
    {
        internal double Distance(Position p) => Math.Sqrt((X-p.X)*(X-p.X)+(Z-p.Z)*(Z-p.Z));
        internal bool Valid => double.IsFinite(X) && double.IsFinite(Z) && X >= 0 && X <= 15000 && Z >= 0 && Z <= 15000;
        internal Position Mix(Position p,double f) => new(X+(p.X-X)*f,Z+(p.Z-Z)*f);
    }
    internal sealed record Sample(double Time, Position[] Path, double Speed)
    {
        internal Position Point => Path[0];
    }
    internal sealed class Player
    {
        public string Champion { get; }
        public int Team { get; }
        public List<Sample> Samples { get; set; } = new();
        public ReplayVisibilityChange[] EnemyVisibility { get; set; } = Array.Empty<ReplayVisibilityChange>();
        public ReplayItemObservation[] InventoryItems { get; set; } = Array.Empty<ReplayItemObservation>();
        public ReplayInventoryEvent[] InventoryEvents { get; set; } = Array.Empty<ReplayInventoryEvent>();
        public Player(string champion,int team) { Champion=champion; Team=team; }
    }
    internal sealed record Ward(int Owner, string Type, double Start, double? End, Position Point, Sample[] Snapshots)
    {
        public ReplayVisibilityChange[] EnemyVisibility { get; init; } = Array.Empty<ReplayVisibilityChange>();
    }
    internal readonly record struct StructureSite(uint Entity, ReplayStructureKind Kind, int Team, Position Point);
    internal sealed record Camp(string Name, Position Point, double Start, double? End);
    internal sealed record Attachment(int Player,int Host,double Start,double End,double HostUntil);
    internal sealed class Match
    {
        public double Duration;
        public Player[] Players = Array.Empty<Player>();
        public List<Ward> Wards = new();
        public List<Camp> Camps = new();
        public List<Attachment> Attachments = new();
        public string Notice = "";
        public Match() {}
        public List<ReplayObjectiveObservation> Objectives = new();
        public List<ReplayChampionStatus> ChampionStates = new();
        public List<ReplayBuildingObservation> BuildingObservations = new();
        public List<ReplayStructureDestruction> StructureDestructions = new();
        public List<StructureSite> StructureSites = new();
        public List<ReplayTurretPlating> TurretPlating = new();
        public List<ReplayDamageObservation> DamageObservations = new();
        // Fresh-read diagnostic only; old cache hits must not pretend to have
        // audited a packet family that was not persisted in the cache schema.
        [System.Text.Json.Serialization.JsonIgnore]
        public Packet309ClockAudit? Packet309Clocks;
    }
    private readonly record struct Clock(int Chunk,double Time,float Extra);
    private sealed record Creation(Clock At,uint Entity,byte[] Bytes);
    private sealed record Signal(uint Entity,int Packet,byte[] Bytes);
    internal static bool IsPlayer(uint e) => e >= First && e < First+10;
    internal static int Index(uint e) => (int)(e-First);
    private static void Check(bool condition,string message) { if(!condition) throw new InvalidDataException(message); }
    private static string Text(JsonElement e,string key) => e.TryGetProperty(key,out var v)?v.ToString():"";
    private static int Number(JsonElement e,string key) => int.TryParse(Text(e,key),out int n)?n:-1;
    internal static string NameKey(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    private static byte[] Translate(byte[] raw) { var p=new byte[raw.Length]; for(int i=0;i<p.Length;i++) p[i]=Codec[raw[i]]; return p; }
    private static Position World(int x,int z) => new(7358+2*x,7412+2*z);
    private static Position? FloatPosition(byte[] raw)
    {
        if(raw.Length!=63) return null;
        var p=Translate(raw);
        var q=new Position(BitConverter.ToSingle(p,47),BitConverter.ToSingle(p,51));
        double dx=BitConverter.ToSingle(p,55), dz=BitConverter.ToSingle(p,59);
        return q.Valid && Math.Abs(dx*dx+dz*dz-1)<1e-6?q:null;
    }
    // Shared layout: first coordinate pair absolute signed int16, later axes use a
    // bitmap of signed byte deltas or absolute signed int16. Reject incomplete bodies.
    private static Position[]? Path(byte[] p,ref int at,int n)
    {
        if(n<1||n>64) return null;
        int width=(2*n-2+7)/8, bitmap=at; at+=width;
        if(at>p.Length) return null;
        var result=new Position[n]; int x=0,z=0;
        for(int k=0;k<2*n;k++)
        {
            bool delta=k>=2&&(p[bitmap+(k-2)/8]&(1<<((k-2)%8)))!=0;
            if(at+(delta?1:2)>p.Length) return null;
            int value=delta?(sbyte)p[at]:BitConverter.ToInt16(p,at);
            at+=delta?1:2;
            if(k%2==0) x=delta?x+value:value;
            else { z=delta?z+value:value; var q=World(x,z); if(!q.Valid) return null; result[k/2]=q; }
        }
        return result;
    }
    private static List<(uint Entity, double Speed,Position[] Points)>? Group(byte[] p)
    {
        int at=0; var entries=new List<(uint,double,Position[])>();
        while(at<p.Length)
        {
            if(p.Length-at<10||entries.Count>=512) return null;
            int flags=BitConverter.ToUInt16(p,at); uint e=BitConverter.ToUInt32(p,at+2);
            double speed=BitConverter.ToSingle(p,at+6); at+=10;
            if((flags>>8)!=0&&(flags>>8)!=2||e<0x40000000||e>=0x41000000||!double.IsFinite(speed)||speed<0||speed>3000) return null;
            if((flags&1)!=0) at++;
            var pts=Path(p,ref at,(flags&255)>>1);
            if(pts==null) return null;
            entries.Add((e,speed,pts));
        }
        return entries.Count==0?null:entries;
    }
    private static void Movement(byte[] raw,double time,Player[] players)
    {
        // Each candidate suffix uses even bytes then reversed odd bytes, with a
        // fixed byte subtraction. Only a unique full-consumption parse is accepted.
        List<(uint Entity,double Speed,Position[] Points)>? chosen=null;
        if(raw.Length>65536) return;
        for(int st=3;st<Math.Min(12,raw.Length-12);st++)
        {
            var p=new byte[raw.Length-st]; int a=0;
            for(int i=st;i<raw.Length;i+=2) p[a++]=unchecked((byte)(raw[i]-0x97));
            for(int i=st+1+2*((raw.Length-st-2)/2);i>=st+1;i-=2) p[a++]=unchecked((byte)(raw[i]-0x97));
            var group=Group(p); if(group==null) continue;
            if(chosen!=null) return; chosen=group;
        }
        if(chosen==null) return;
        foreach(var entry in chosen) if(IsPlayer(entry.Entity)) players[Index(entry.Entity)].Samples.Add(new(time,entry.Points,entry.Speed));
    }
    private static Sample? Keyframe(byte[] raw,uint entity,double t)
    {
        var p=Translate(raw); int n=p.Length;
        if(n>=16)
        {
            var q=new Position(BitConverter.ToSingle(p,n-16),BitConverter.ToSingle(p,n-12));
            double dx=BitConverter.ToSingle(p,n-8),dz=BitConverter.ToSingle(p,n-4);
            if(q.Valid&&q.X>50&&q.Z>50&&Math.Abs(dx*dx+dz*dz-1)<1e-6) return new(t,new[]{q},0);
        }
        var id=BitConverter.GetBytes(entity); int i=n-4;
        while(i>=0&&!p.AsSpan(i,4).SequenceEqual(id)) i--;
        if(i<9||i+8>=n||p[i-7]!=2||p[i-1]!=0) return null;
        int count=BitConverter.ToUInt16(p,i-2); double speed=BitConverter.ToSingle(p,i+4);
        if(count<2||count>64||count%2!=0||!double.IsFinite(speed)||speed<=0||speed>=3000) return null;
        int at=i+8; var pts=Path(p,ref at,count/2);
        return pts!=null&&at==n?new(t,pts,speed):null;
    }
    internal static readonly (string Name,Position Point)[] Anchors = {
        ("Blue Wolves",new(3813,6467)),("Blue Blue Buff",new(3894,7870)),("Blue Gromp",new(2178,8430)),
        ("Red Blue Buff",new(11032,6991)),("Blue Red Buff",new(7765,4020)),("Red Red Buff",new(7102,10901)),
        ("Red Gromp",new(12626,6434)),("Red Wolves",new(10980,8357)),("Blue Raptors",new(6969,5422)),
        ("Red Raptors",new(7861,9575)),("Blue Krugs",new(8390,2675)),("Red Krugs",new(6449,12199)),("Dragon",new(9838,4398))
    };
    internal static Match Read(string file,PerformanceMatch expected,CancellationToken cancel)
    {
        using var stream=File.OpenRead(file); using var reader=new BinaryReader(stream,Encoding.UTF8,true);
        var envelope=ReadEnvelope(reader,cancel);
        long start=envelope.Start,end=envelope.End;var stats=envelope.Stats;
        var packet309Clocks = new Packet309ClockAudit();
        var result=new Match{Duration=envelope.Duration,Packet309Clocks=packet309Clocks};
        Check(expected.Map==null||expected.Map==11,"Only Summoner's Rift is supported.");
        Check(Math.Abs(expected.Seconds-result.Duration)<=15,"This replay does not match the selected game. Open the corresponding match in Analytics, then choose its replay.");
        result.Players=stats.Select(s=>new Player(Text(s,"SKIN"),Number(s,"TEAM"))).ToArray();
        Check(result.Players.All(p=>p.Team is 100 or 200)&&result.Players.Count(p=>p.Team==100)==5,"Unsupported roster.");
        Check(expected.Players.Count==10&&result.Players.All(p=>expected.Players.Count(q=>q.Team==p.Team&&NameKey(q.Champion)==NameKey(p.Champion))==1),"The champions in this replay do not match the selected game. Open the corresponding match in Analytics, then choose its replay.");
        var fileName=System.IO.Path.GetFileNameWithoutExtension(file).Replace('-','_');
        Check(!ReplayMapFiles.HasMatchName(fileName)||string.Equals(fileName,expected.Id,StringComparison.OrdinalIgnoreCase),"The replay belongs to a different match. Expected replay: "+expected.Id.Replace('_','-')+".rofl. Open the corresponding match in Analytics, or choose this game's replay.");
        var visibility = new Dictionary<uint, List<VisibilitySignal>>();
        var structures = new StructureTrace();
        var inventory = result.Players.Select(_ => new List<ReplayInventoryEvent>()).ToArray();
        var creates=new Dictionary<uint,Creation>(); var placements=new Dictionary<uint,(int Owner,Clock At)>();
        var positions=new Dictionary<(uint,Clock),Position>(); var snapshots=new Dictionary<uint,List<Sample>>();
        var ends=new Dictionary<uint,List<double>>(); var keyPresence=new Dictionary<int,HashSet<uint>>(); var keyTimes=new Dictionary<int,double>();
        var signals=new Dictionary<Clock,List<Signal>>(); var notes=new List<string>();
        var deathSignals = new Dictionary<(Clock At, int Victim), DeathSignals>();
        var respawnMarkers = new List<(Clock At, int Player)>();
        var recallEdges = new List<(Clock At, int Player, RecallEdge Edge)>();
        var teleportEdges = new List<(Clock At, int Player, TeleportEdge Edge, TeleportToken? Token)>();
        int yuumi=Array.FindIndex(result.Players,p=>NameKey(p.Champion)=="yuumi");
        int chunks=0,blocks=0; long decoded=0;
        stream.Position=start;
        using var zstd=new Decompressor(); zstd.SetParameter(ZstdSharp.Unsafe.ZSTD_dParameter.ZSTD_d_windowLogMax,23);
        while(stream.Position<end)
        {
            cancel.ThrowIfCancellationRequested();
            Check(end-stream.Position>=18&&++chunks<=10000,"Invalid replay chunk.");
            reader.ReadUInt32(); reader.ReadUInt32(); int kind=reader.ReadByte();
            int raw=reader.ReadInt32(), compressed=reader.ReadInt32(); reader.ReadByte();
            int stored=compressed==0?raw:compressed; decoded+=raw;
            Check(raw>=0&&compressed>=0&&raw<=ChunkLimit&&stored<=ChunkLimit&&decoded<=256L*1024*1024&&stored<=end-stream.Position,"Invalid replay chunk size.");
            var bytes=reader.ReadBytes(stored);
            if(compressed!=0) { var dest=new byte[raw]; Check(zstd.Unwrap(bytes.AsSpan(),dest.AsSpan())==raw,"Invalid compressed replay chunk."); bytes=dest; }
            if(kind!=1&&kind!=2) continue;
            using var mem=new MemoryStream(bytes,false); using var r=new BinaryReader(mem);
            double time=0; uint entity=0; int packet=0; (Clock At,int Owner,int Block)? lastOwner=null;
            var respawnSignals = new Dictionary<(Clock At, int Player), RespawnSignal>();
            var recallSignals = new Dictionary<(Clock At, int Player), RecallSignal>();
            var teleportSignals = new Dictionary<(Clock At, int Player), TeleportFrame>();
            while(mem.Position<mem.Length)
            {
                if((++blocks&4095)==0) cancel.ThrowIfCancellationRequested();
                Check(blocks<=4000000,"Replay block limit exceeded.");
                int flag=r.ReadByte(); time=(flag&128)!=0?time+r.ReadByte()/1000.0:r.ReadSingle();
                float extra=r.ReadSingle(); int size=(flag&16)!=0?r.ReadByte():r.ReadInt32();
                if((flag&64)==0) packet=r.ReadUInt16();
                entity=(flag&32)!=0?unchecked((uint)(entity+r.ReadSByte())):r.ReadUInt32();
                Check(double.IsFinite(time)&&float.IsFinite(extra)&&size>=0&&size<=mem.Length-mem.Position,"Invalid replay packet.");
                int channel=flag&15;
                if (kind == 1 && channel == 2 && packet == 309)
                    packet309Clocks.Observe(bytes.AsSpan((int)mem.Position, size), extra);
                if (channel == 1 && time >= 0 && time <= result.Duration &&
                    IsStructurePacket(kind, packet, size, entity, time))
                    structures.Read(kind, packet, entity, new Clock(chunks, time, extra), bytes.AsSpan((int)mem.Position, size));
                if (kind == 1 && channel == 1 && packet == 530 && size is >= 16 and <= 19 &&
                    time >= 0 && time <= result.Duration)
                {
                    int attacker = ReadDamageSource(entity, bytes.AsSpan((int)mem.Position, size));
                    if (attacker >= 0) result.DamageObservations.Add(new(attacker, entity, time));
                }
                if (kind == 1 && channel == 1 && IsPlayer(entity) &&
                    (packet is 840 or 797 or 226 or 415 or 1214) && time >= 0 && time <= result.Duration)
                    ReadInventoryPacket(packet, time, bytes.AsSpan((int)mem.Position, size), inventory[Index(entity)]);
                if (kind == 1 && channel == 1 && (packet is 66 or 696) && size == 2)
                {
                    if (time >= 0 && time <= result.Duration)
                    {
                        var clock = new Clock(chunks, time, extra);
                        // The first team signal can precede the ward placement marker.
                        // Keep those from the creation frame, then only follow known wards and the roster.
                        if (IsPlayer(entity) || placements.ContainsKey(entity) ||
                            (creates.TryGetValue(entity, out var creation) && creation.At == clock))
                            ReadVisibility(clock, packet, bytes.AsSpan((int)mem.Position, size), entity, visibility);
                    }
                    mem.Position += size;
                    continue;
                }
                if (kind == 1 && channel == 1 && IsPlayer(entity) &&
                    time >= 0 && time <= result.Duration && IsDeathSignal(packet, size))
                {
                    ReadDeathSignal(r, size, packet, new Clock(chunks, time, extra), Index(entity), deathSignals);
                    continue;
                }
                if (kind == 1 && channel == 1 && IsPlayer(entity) &&
                    time >= 0 && time <= result.Duration && IsRespawnSignal(packet, size))
                {
                    int player = Index(entity);
                    ReadRespawnSignal(r, size, packet, new Clock(chunks, time, extra), player,
                        result.Players[player].Team, respawnSignals);
                    continue;
                }
                if (kind == 1 && channel == 1 && IsPlayer(entity) &&
                    time >= 0 && time <= result.Duration && IsRecallSignal(packet, size))
                {
                    int player = Index(entity);
                    var signal = ClassifyRecallSignal(packet, bytes.AsSpan((int)mem.Position, size),
                        result.Players[player].Team);
                    if (signal != RecallSignal.None)
                    {
                        var key = (new Clock(chunks, time, extra), player);
                        recallSignals[key] = recallSignals.GetValueOrDefault(key) | signal;
                    }
                }
                if (kind == 1 && channel == 1 && IsPlayer(entity) &&
                    time >= 0 && time <= result.Duration && IsTeleportSignal(packet, size))
                    ReadTeleportSignal(packet, bytes.AsSpan((int)mem.Position, size),
                        new Clock(chunks, time, extra), Index(entity), teleportSignals);
                if(!(channel==1&&(packet is 187 or 1012 or 1143 or 338 or 1197||yuumi>=0&&packet is 758 or 1025 or 882)||kind==1&&channel==2&&packet==96))
                { mem.Position+=size; continue; }
                byte[] p=r.ReadBytes(size); var at=new Clock(chunks,time,extra);
                if(channel==2) { Movement(p,time,result.Players); continue; }
                if(packet==1012)
                {
                    if(kind==2&&IsPlayer(entity)) { if(Keyframe(p,entity,time) is {} sample) result.Players[Index(entity)].Samples.Add(sample); }
                    if(FloatPosition(p) is {} q)
                    {
                        if(kind==1) positions.TryAdd((entity,at),q);
                        else { if(!snapshots.TryGetValue(entity,out var list)) snapshots[entity]=list=new(); list.Add(new(time,new[]{q},0)); }
                    }
                }
                else if(packet==187&&p.Length>0)
                {
                    if(kind==2&&(p[0]&4)!=0)
                    {
                        if(!keyPresence.TryGetValue(chunks,out var set)) keyPresence[chunks]=set=new();
                        set.Add(entity); keyTimes.TryAdd(chunks,time);
                    }
                    else if(kind==1&&(p[0]&4)==0) creates.TryAdd(entity,new(at,entity,p));
                }
                else if(kind==1&&packet==1143&&IsPlayer(entity)&&size>=2&&size<=4) lastOwner=(at,Index(entity),blocks);
                else if(kind==1&&packet==338&&size==3&&p[2]==238&&lastOwner is {} owner&&owner.At==at&&blocks-owner.Block<=32)
                { placements.TryAdd(entity,(owner.Owner,at)); lastOwner=null; }
                else if(kind==1&&packet==1197)
                { if(!ends.TryGetValue(entity,out var list)) ends[entity]=list=new(); list.Add(time); }
                else if(kind==1&&yuumi>=0&&IsPlayer(entity)&&packet is 758 or 1025 or 882)
                { if(!signals.TryGetValue(at,out var list)) signals[at]=list=new(); list.Add(new(entity,packet,p)); }
            }
            CollectRecallEdges(recallSignals, recallEdges);
            CollectTeleportEdges(teleportSignals, teleportEdges);
            foreach (var group in respawnSignals)
                if (group.Value == RespawnSignal.Corroborated) respawnMarkers.Add(group.Key);
        }
        foreach(var player in result.Players) player.Samples.Sort((a,b)=>a.Time.CompareTo(b.Time));
        Check(result.Players.All(p=>p.Samples.Count>0),"No supported champion positions were found.");
        for (int i = 0; i < result.Players.Length; i++)
        {
            result.Players[i].EnemyVisibility = EnemyVisibilityFor(visibility.GetValueOrDefault(First + (uint)i),
                result.Players[i].Team, 0, result.Duration);
            result.Players[i].InventoryEvents = inventory[i].OrderBy(e => e.Time).ToArray();
            result.Players[i].InventoryItems = result.Players[i].InventoryEvents
                .Where(e => e.Kind == ReplayInventoryEventKind.Set && e.ItemId.HasValue)
                .Select(e => new ReplayItemObservation(e.Time, e.ItemId!.Value, e.Slot, e.ReportedGoldValue)).ToArray();
        }
        result.DamageObservations.RemoveAll(e =>
        {
            int targetTeam = IsPlayer(e.TargetEntity)
                ? result.Players[Index(e.TargetEntity)].Team
                : structures.InitialTeam(e.TargetEntity);
            return targetTeam == 0 || targetTeam == result.Players[e.Attacker].Team;
        });
        structures.AddObservations(result);
        AddChampionDeaths(result, deathSignals);
        AddChampionRespawns(result, respawnMarkers, deathSignals);
        AddChampionRecalls(result, recallEdges);
        AddTeleports(result, teleportEdges);
        result.ChampionStates.Sort((a, b) =>
        {
            int order = a.Time.CompareTo(b.Time);
            return order != 0 ? order : a.Player.CompareTo(b.Player);
        });
        bool wardCounts=Enumerable.Range(0,10).All(i=>placements.Values.Count(p=>p.Owner==i)==Number(stats[i],"WARD_PLACED"));
        if(!wardCounts) notes.Add("Ward events could not be verified against match totals.");
        else
        {
            foreach(var pair in placements)
            {
                uint e=pair.Key; var w=pair.Value;
                if(!creates.TryGetValue(e,out var c)||c.At!=w.At||c.Bytes.Length<=21||!positions.TryGetValue((e,c.At),out var q)) continue;
                double? finish=ends.TryGetValue(e,out var list)&&list.Count==1?list[0]:null;
                if(finish<=w.At.Time) continue;
                // Do not infer a live interval if the recorded keyframes contradict it.
                if(keyPresence.Any(k=>k.Value.Contains(e)!=(w.At.Time<keyTimes[k.Key]&&(finish==null||finish>keyTimes[k.Key])))) continue;
                string type = WardType(c.Bytes.AsSpan(21), result.Players[w.Owner].InventoryEvents, w.At.Time);
                result.Wards.Add(new Ward(w.Owner, type, w.At.Time, finish, q,
                    snapshots.GetValueOrDefault(e)?.OrderBy(s => s.Time).ToArray() ?? Array.Empty<Sample>())
                {
                    EnemyVisibility = EnemyVisibilityFor(visibility.GetValueOrDefault(e),
                        result.Players[w.Owner].Team, w.At.Time, finish ?? result.Duration, c.At)
                });
            }
            if(result.Wards.Count!=placements.Count) notes.Add("Some ward positions or lifetimes are unavailable.");
            for(int i=0;i<10;i++) if(result.Wards.Count(w=>w.Owner==i&&w.Type=="Control ward")!=Number(stats[i],"WARD_PLACED_DETECTOR"))
            { for(int j=0;j<result.Wards.Count;j++) if(result.Wards[j].Owner==i&&result.Wards[j].Type=="Control ward") result.Wards[j]=result.Wards[j] with{Type="Unknown ward"}; }
        }
        foreach(var c in creates.Values)
        {
            bool alt=c.Bytes.AsSpan().IndexOf(AlternateCamp)>=0;
            if(!alt&&c.Bytes.AsSpan().IndexOf(CampSignature)<0||!positions.TryGetValue((c.Entity,c.At),out var q)) continue;
            var nearest=Anchors.OrderBy(a=>a.Point.Distance(q)).First();
            if(nearest.Point.Distance(q)>=200) continue;
            double? finish=ends.TryGetValue(c.Entity,out var list)&&list.Count==1?list[0]:null;
            if(finish<=c.At.Time||alt&&(nearest.Name!="Red Blue Buff"||finish==null||Math.Abs(finish.Value-c.At.Time-300)>1)) continue;
            if(keyPresence.Any(k=>k.Value.Contains(c.Entity)!=(c.At.Time<=keyTimes[k.Key]&&(finish==null||finish>keyTimes[k.Key])))) continue;
            result.Camps.Add(new(nearest.Name,q,c.At.Time,finish));
        }
        if(yuumi>=0)
        {
            (double Start,int Host)? active=null;
            foreach(var group in signals.OrderBy(k=>k.Key.Time))
            {
                uint y=First+(uint)yuumi; var at=group.Key;
                var state=group.Value.FirstOrDefault(v=>v.Entity==y&&v.Packet==882&&v.Bytes.Length==1);
                if(state==null) continue;
                if(state.Bytes[0]==0xac)
                {
                    var hosts=group.Value.Where(v=>v.Entity!=y&&v.Packet==758&&v.Bytes.Length==13&&v.Bytes[0]==0x6a&&v.Bytes[1]==0x35&&v.Bytes.AsSpan(4).SequenceEqual(AttachTail)&&result.Players[Index(v.Entity)].Team==result.Players[yuumi].Team&&group.Value.Any(a=>a.Entity==v.Entity&&a.Packet==1025&&a.Bytes.Length==33)).ToArray();
                    active=hosts.Length==1?(at.Time,Index(hosts[0].Entity)):null;
                }
                else if(state.Bytes[0]==0xa4&&active is {} link)
                {
                    var ending=group.Value.Where(v=>v.Entity!=y&&v.Packet==758&&v.Bytes.Length==1&&v.Bytes[0]==0x6b).ToArray();
                    double until=at.Time;
                    if(ending.Length!=1||Index(ending[0].Entity)!=link.Host)
                    {
                        var release=signals.Where(v=>v.Key.Time>at.Time-1&&v.Key.Time<at.Time&&v.Value.Any(a=>a.Entity==First+(uint)link.Host&&a.Packet==1025&&a.Bytes.Length==1&&a.Bytes[0]==0xf4)).Select(v=>v.Key.Time).ToArray();
                        until=release.Length==1?release[0]:link.Start;
                    }
                    if(at.Time>link.Start) result.Attachments.Add(new(yuumi,link.Host,link.Start,at.Time,until));
                    active=null;
                }
            }
            if(active is {} last) notes.Add("The final Yuumi attachment is incomplete.");
        }
        result.Notice=string.Join(" ",notes);
        return result;
    }

    internal readonly record struct LocatedPosition(Position Point, ReplayEvidence Evidence)
    {
        internal bool Uncertain => Evidence is ReplayEvidence.Projected or ReplayEvidence.LastKnown or ReplayEvidence.Unknown;
    }
    internal static LocatedPosition? At(Player player,double t)
    {
        var a=player.Samples; int lo=0,hi=a.Count;
        while(lo<hi) { int m=lo+(hi-lo)/2; if(a[m].Time<=t)lo=m+1;else hi=m; }
        // Never borrow a future observation for the opening of a replay.
        if(lo==0) return null;
        var u=a[lo-1]; double age=t-u.Time; var p=u.Point;
        if(age<.025) return new(p,ReplayEvidence.Recorded);
        if(lo<a.Count)
        {
            var v=a[lo]; double dt=v.Time-u.Time, distance=p.Distance(v.Point);
            // A movement discontinuity snaps at its observation. A death
            // candidate alone doesn't establish the champion's later position.
            if(dt>0&&dt<=4&&distance<=1500&&distance<=Math.Max(450,u.Speed*1.5+100)*dt+80)
            {
                double f=Math.Clamp(age/dt,0,1);
                if(u.Path.Length>1&&u.Speed>0)
                {
                    var end=Along(u.Path,u.Speed*dt); var now=Along(u.Path,u.Speed*age);
                    if(end.Distance(v.Point)<=100)
                    { var q=new Position(now.X+f*(v.Point.X-end.X),now.Z+f*(v.Point.Z-end.Z)); if(q.Valid)return new(q,ReplayEvidence.Interpolated); }
                }
                return new(p.Mix(v.Point,f),ReplayEvidence.Interpolated);
            }
        }
        // A waypoint is an observed *plan*, not a future position. Only the
        // researched opening projection is used, always visibly uncertain.
        if(t<=60&&u.Path.Length>1&&u.Speed>0)return new(Along(u.Path,u.Speed*Math.Min(age,15)),ReplayEvidence.Projected);
        return new(p,ReplayEvidence.LastKnown);
    }
    private static Position Along(Position[] path,double remaining)
    {
        for(int i=1;i<path.Length;i++){double d=path[i-1].Distance(path[i]);if(d>0&&remaining<d)return path[i-1].Mix(path[i],remaining/d);remaining-=d;}
        return path[^1];
    }
}
