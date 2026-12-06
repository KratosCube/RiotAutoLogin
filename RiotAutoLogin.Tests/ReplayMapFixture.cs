using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RiotAutoLogin.Models;
using ZstdSharp;

// Synthetic ROFL2, with no private replay or player data. The inverse lookup is
// pinned fixture data from the handoff, independent of the reader at runtime.
internal static class ReplayMapFixture
{
    private static readonly byte[] Inverse = Convert.FromHexString("a671200b382edced7522d210777f67f53db9469d2ba827e8a3fa1512bae38f8259bdb1c5a03f92192536837649510293efbbdf6833b294f8c26dc84d1ff01d9800139ec6abe0b3e9d585d7313ea5a92cf21b56303b7399792f1ecbde64607ddb405a3aaa66b68cda9a1691b8878b245e0ecf78093981c1ada186d1ea2d97bf0d7b5262e284e4eb47896b4223289ca2d3035dec058d747245e52957f6a453f1d621b7d80aff8a1cf7c35f4834ce0c6ac79b0443acd9883c0f6f4ab47e9fd41a2a08ee4efc5bfe4be77cfdb06165e118a7703237016341355cf9fb07c96cf3544c80f458af8e96959014c4d069ccbec01706b5bce66e7a11504faeca44dd55cd26");
    internal static readonly string[] Champions = { "Ahri", "LeeSin", "Jinx", "Lulu", "Camille", "Syndra", "Lillia", "Caitlyn", "Nautilus", "Gnar" };
    internal static PerformanceMatch Match() => new() { Id="EUN1_123", Map=11, Seconds=360, OwnId=1, Queue=420, Patch="16.23", Players=Champions.Select((c,i)=>new PerformancePlayer {Id=i+1,Champion=c,Team=i<5?100:200}).ToList() };
    internal static void Write(string file, bool compressed=false, bool championDeaths=false)
    {
        using var output=File.Create(file);using var w=new BinaryWriter(output);
        w.Write(new byte[]{82,73,79,84,2,0});w.Write(Convert.FromHexString("8bbfcd5af2bc92db"));
        string build="16.23.841.8428";w.Write((byte)build.Length);w.Write(Encoding.ASCII.GetBytes(build));
        using var key=new MemoryStream();using(var b=new BinaryWriter(key,Encoding.UTF8,true))
            for(int i=0;i<10;i++)Packet(b,0,1,1012,0x40000151u+(uint)i,Position(1000+i*1000,1500+i*900,16));
        Chunk(w,2,key.ToArray(),compressed);
        using var game=new MemoryStream();using(var b=new BinaryWriter(game,Encoding.UTF8,true))
        {
            // Recorded waypoint plan: (5000,7000) -> (5400,7000).
            using var route=new MemoryStream();using(var r=new BinaryWriter(route,Encoding.UTF8,true))
            { r.Write((ushort)4);r.Write(0x40000151u);r.Write(400f);r.Write((byte)0);r.Write((short)-1179);r.Write((short)-206);r.Write((short)-979);r.Write((short)-206); }
            var body=route.ToArray();var movement=new byte[body.Length+3];Array.Fill(movement,(byte)255);
            int half=(body.Length+1)/2;
            for(int i=0;i<body.Length;i++)movement[3+i]=unchecked((byte)((i%2==0?body[i/2]:body[half+(body.Length-2-i)/2])+0x97));
            Packet(b,1,2,96,0x40000151u,movement);
            Packet(b,10,1,1143,0x40000151u,new byte[]{0,0});
            Packet(b,10,1,338,0x40001000u,new byte[]{0,0,238});
            var ward=new byte[22];ward[21]=0x42;Packet(b,10,1,187,0x40001000u,ward);
            Packet(b,10,1,1012,0x40001000u,Position(5000,7000,63));
            Packet(b,60,1,1197,0x40001000u,Array.Empty<byte>());
            Packet(b,50,1,187,0x40002000u,Convert.FromHexString("322119a9093c955221ca9f523cc1b7f43cc61fcac6"));
            Packet(b,50,1,1012,0x40002000u,Position(3894,7870,63));
            Packet(b,350,1,1197,0x40002000u,Array.Empty<byte>());
            if (championDeaths)
            {
                const uint ahri = 0x40000151, leeSin = 0x40000152, syndra = 0x40000156;
                byte[] firstDeath = { 0xaf, 1 }; // K=0, A=0, D=1, all inline.
                DeathPackets(100.5f, ahri, 13, firstDeath);
                DeathPackets(100.5f, ahri, 13, firstDeath); // Identical packet repeats.
                DeathPackets(100.5f, syndra, 209, firstDeath); // Simultaneous, different victim/killer.
                DeathPackets(140, ahri, 13, new byte[] { 0x97, 1 }); // Inline D=2.
                DeathPackets(180, ahri, 13, new byte[] { 0x41, 0, 114, 222, 22 }); // Dynamic K,A,D=3.
                DeathPackets(210, leeSin, 13, firstDeath, killerClock: 1); // Different second clock.
                DeathPackets(240, leeSin, 246, firstDeath); // Allied player, reject.
                DeathPackets(270, leeSin, 13, new byte[] { 0xbf, 1 }); // D=0, reject.
                DeathPackets(300, leeSin, 255, firstDeath); // Unmapped killer.
                DeathPackets(330, leeSin, 13, firstDeath);
                Packet(b,330,1,1183,leeSin,new byte[]{66,235}); // Conflicting killers.

                void DeathPackets(float time, uint victim, byte killer, byte[] kda, float killerClock = 0)
                {
                    Packet(b,time,1,67,victim,new byte[5]);
                    Packet(b,time,1,1183,victim,new byte[]{killer,235},killerClock);
                    Packet(b,time,1,700,victim,kda);
                }
            }
        }
        Chunk(w,1,game.ToArray(),compressed);
        w.Write(new byte[256]);
        byte[] meta=JsonSerializer.SerializeToUtf8Bytes(new {gameLength=360000,statsJson=JsonSerializer.Serialize(Champions.Select((c,i)=>new {SKIN=c,TEAM=i<5?100:200,WARD_PLACED=i==0?1:0,WARD_PLACED_DETECTOR=0}))});
        w.Write(meta);w.Write(meta.Length);
    }
    private static byte[] Position(float x,float z,int length)
    {
        byte[] data=new byte[length];int offset=length-16;
        BitConverter.GetBytes(x).CopyTo(data,offset);BitConverter.GetBytes(z).CopyTo(data,offset+4);BitConverter.GetBytes(1f).CopyTo(data,offset+8);
        return data.Select(v=>Inverse[v]).ToArray();
    }
    private static void Packet(BinaryWriter b,float time,int channel,ushort packet,uint entity,byte[] payload,float extraClock=0)
    {b.Write((byte)(channel|16));b.Write(time);b.Write(extraClock);b.Write((byte)payload.Length);b.Write(packet);b.Write(entity);b.Write(payload);}
    private static void Chunk(BinaryWriter w,byte kind,byte[] raw,bool compressed)
    {
        byte[] stored=raw;
        if(compressed){using var z=new Compressor(3);stored=z.Wrap(raw).ToArray();}
        w.Write(0u);w.Write(0u);w.Write(kind);w.Write(raw.Length);w.Write(compressed?stored.Length:0);w.Write((byte)0);w.Write(stored);
    }
}
