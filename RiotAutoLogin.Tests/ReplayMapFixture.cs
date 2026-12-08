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
    internal static void Write(string file, bool compressed=false, bool championDeaths=false, bool championRecalls=false, bool championTeleports=false, bool vision=false,
        bool inventory=false, bool lateFarsight=false, bool structures=false, bool packet309Clocks=false)
    {
        using var output=File.Create(file);using var w=new BinaryWriter(output);
        w.Write(new byte[]{82,73,79,84,2,0});w.Write(Convert.FromHexString("8bbfcd5af2bc92db"));
        string build="16.23.841.8428";w.Write((byte)build.Length);w.Write(Encoding.ASCII.GetBytes(build));
        const uint turret = 0x4000012b;
        const uint inhibitor = 0x4000012d;
        const uint nexus = 0x4000014f;
        const uint nexusGeometry = 0x40000250;
        const uint fountain = 0x4000013f;
        const uint disputedTurret = 0x4000013d;
        using var key=new MemoryStream();using(var b=new BinaryWriter(key,Encoding.UTF8,true))
        {
            for(int i=0;i<10;i++)Packet(b,0,1,1012,0x40000151u+(uint)i,Position(1000+i*1000,1500+i*900,16));
            if (packet309Clocks) Packet(b, 0, 2, 309, 0, Packet309Payload(20), 20);
            if (vision) Packet(b, 0, 1, 66, 0x40000151, new byte[] { 0x77, 0xdb });
            if (structures)
            {
                var turretSignature = new byte[41];
                Convert.FromHexString("bf74f58974ad").CopyTo(turretSignature, 0);
                Packet(b, 0, 1, 944, turret, Convert.FromHexString("b154cc7ac0de3573ce09d873"));
                Packet(b, 0, 1, 1012, turret, turretSignature);
                var fountainSignature = new byte[41];
                Convert.FromHexString("bf74f57672ad").CopyTo(fountainSignature, 0);
                Packet(b, 0, 1, 1012, fountain, fountainSignature);
                Packet(b, 0, 1, 944, fountain, Convert.FromHexString("b1584c7aad70737317ec7373"));
                Packet(b, 0, 1, 66, fountain, new byte[] { 0x77, 0x8f });
                Packet(b, 0, 1, 1012, disputedTurret, turretSignature);
                Packet(b, 0, 1, 66, disputedTurret, new byte[] { 0x77, 0x8f });
                Packet(b, 0, 1, 944, disputedTurret, Convert.FromHexString("b1584c7aad70737317ec7373"));
                Packet(b, 0, 1, 944, disputedTurret, Convert.FromHexString("b1584c7aadff737317957373"));
                Packet(b, 0, 1, 66, turret, new byte[] { 0x77, 0x8f });
                Packet(b, 0, 1, 1012, inhibitor, Convert.FromHexString("be71a6"));
                Packet(b, 0, 1, 944, inhibitor, Convert.FromHexString("b154cc7ac0de3573ce09d873"));
                Packet(b, 0, 1, 947, inhibitor, new byte[] { 0x91 });
                Packet(b, 0, 1, 1012, nexus, Convert.FromHexString("be71a6"));
                var model = new byte[68];
                model[0] = 0xcc;
                Convert.FromHexString("cddd9eebed0cebebcddddeeb").CopyTo(model, 29);
                Packet(b, 0, 1, 187, nexusGeometry, model);
                Packet(b, 0, 1, 944, nexusGeometry, Convert.FromHexString("b158dd6ace61b973ce61f173"));
            }
        }
        Chunk(w,2,key.ToArray(),compressed);
        using var game=new MemoryStream();using(var b=new BinaryWriter(game,Encoding.UTF8,true))
        {
            if (structures)
            {
                Packet(b, 0, 1, 1182, turret, Convert.FromHexString("5ca5775a758d475aeb2e47d0a675515245"));
                Packet(b, 0, 1, 410, turret, Convert.FromHexString("5f87b34d881531f1f1a1e48ffd158f439c"));
            }
            // Recorded waypoint plan: (5000,7000) -> (5400,7000).
            using var route=new MemoryStream();using(var r=new BinaryWriter(route,Encoding.UTF8,true))
            { r.Write((ushort)4);r.Write(0x40000151u);r.Write(400f);r.Write((byte)0);r.Write((short)-1179);r.Write((short)-206);r.Write((short)-979);r.Write((short)-206); }
            var body=route.ToArray();
            Packet(b,1,2,96,0x40000151u,EncodeMovement(body));
            if (packet309Clocks)
            {
                Packet(b, 2, 2, 309, 0, Packet309Payload(13), 13);
                Packet(b, 3, 2, 309, 0, Packet309Payload(14), 14);
                Packet(b, 4, 2, 309, 0, Packet309Payload(MathF.BitIncrement(15)), 15);
                Packet(b, 5, 2, 309, 0, new byte[5], 16);
                var unknown = Packet309Payload(17); unknown[0] |= 1;
                Packet(b, 6, 2, 309, 0, unknown, 17);
                Packet(b, 7, 2, 309, 0, Packet309Payload(float.NaN), 18);
                Packet(b, 8, 1, 309, 0, Packet309Payload(19), 19);
            }
            if (vision)
            {
                Packet(b, 3, 1, 66, 0x40000151, new byte[] { 0x77, 0x8f }); // Same team.
                Packet(b, 4, 1, 66, 0x40000151, new byte[] { 0x77, 0x00 }); // Unknown selector.
                Packet(b, 5, 1, 66, 0x40000151, new byte[] { 0x77, 0xdb });
                Packet(b, 5, 1, 66, 0x40000151, new byte[] { 0x77, 0xdb }); // Repeat.
                Packet(b, 5, 1, 696, 0x40000151, new byte[] { 0x77, 0xdb }); // Same-tick exit.
                Packet(b, 8, 1, 66, 0x40000151, new byte[] { 0x77, 0xdb });
                Packet(b, 9, 1, 66, 0x40000156, new byte[] { 0x77, 0x8f }); // Blue sees red.
            }
            if (inventory)
            {
                Packet(b, 2, 1, 840, 0x40000151, Convert.FromHexString("433346aeab0fdb926cf024805cfdfd")); // Long Sword.
                Packet(b, 3, 1, 840, 0x40000151, Convert.FromHexString("6727de926cfef6")); // Yellow trinket.
                if (!lateFarsight)
                    Packet(b, 8, 1, 840, 0x40000151, Convert.FromHexString("43dd15226027db9095fef6"));
                Packet(b, 9, 1, 840, 0x40000151, Convert.FromHexString("6727de926cfef6ff")); // Unknown width.
            }
            Packet(b,10,1,1143,0x40000151u,new byte[]{0,0});
            string wardName = inventory ? "3eac1101f313fff305d1fb0d" :
                vision ? "6cd7ee2cca0ac60cb71fca8e" : "42";
            byte[] ward = new byte[21].Concat(Convert.FromHexString(wardName)).ToArray();
            Packet(b,10,1,187,0x40001000u,ward);
            if (vision)
            {
                Packet(b, 10, 1, 66, 0x40001000, new byte[] { 0x77, 0x8f });
                Packet(b, 10, 1, 66, 0x40001000, new byte[] { 0x77, 0xdb }); // Before placement marker.
            }
            Packet(b,10,1,338,0x40001000u,new byte[]{0,0,238});
            Packet(b,10,1,1012,0x40001000u,Position(5000,7000,63));
            if (inventory && lateFarsight)
                Packet(b, 11, 1, 840, 0x40000151, Convert.FromHexString("43dd15226027db9095fef6"));
            if (inventory)
            {
                Packet(b, 12, 1, 797, 0x40000151, Convert.FromHexString("00e4cc4bf53424")); // Clear slot 4.
                Packet(b, 13, 1, 840, 0x40000151, Convert.FromHexString("43dd55cdcd0fdd929af080c1fdfd"));
                Packet(b, 14, 1, 226, 0x40000151, new byte[] { 0x3d }); // Swap slots 0 and 1.
                Packet(b, 15, 1, 1214, 0x40000151, Convert.FromHexString(
                    "3118804410ba6f27db9695fef64410ba6f0fdd969af080c1fdfd"));
                // Count says three entries but the body has only two.
                Packet(b, 16, 1, 415, 0x40000151, Convert.FromHexString(
                    "3118844410ba6f27db9695fef64410ba6f0fdd969af080c1fdfd"));
                Packet(b, 17, 1, 840, 0x40000151, Convert.FromHexString("43dd1522600fdd9071087e0dfdfd"));

            }
            if (vision)
                Packet(b, 45, 1, 696, 0x40001000, new byte[] { 0x77, 0xdb });
            Packet(b,60,1,1197,0x40001000u,Array.Empty<byte>());
            if (vision)
                Packet(b, 61, 1, 66, 0x40001000, new byte[] { 0x77, 0xdb }); // Outside the lifetime.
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

                byte[] blue = Convert.FromHexString("50e13b6424e1aa2424");
                byte[] red = Convert.FromHexString("5e00000000eb74d024eb749424");
                RespawnPackets(124, ahri, blue, -3482, -3475);
                RespawnPackets(124, syndra, red, 3491, 3489);
                RespawnPackets(164, ahri, blue, -3482, -3475, companionClock: 1);
                RespawnPackets(205, ahri, blue, -1179, -206); // Movement is outside the fountain.

                void RespawnPackets(float time, uint player, byte[] marker, short x, short z, float companionClock = 0)
                {
                    Packet(b, time, 1, 1098, player, marker);
                    Packet(b, time, 1, 415, player, new byte[1]);
                    Packet(b, time, 1, 631, player, new byte[1], companionClock);
                    MovementPoint(b, time + .05f, player, x, z);
                }

                void DeathPackets(float time, uint victim, byte killer, byte[] kda, float killerClock = 0)
                {
                    Packet(b,time,1,67,victim,new byte[5]);
                    Packet(b,time,1,1183,victim,new byte[]{killer,235},killerClock);
                    Packet(b,time,1,700,victim,kda);
                }
            }
            if (championRecalls)
            {
                const uint blue = 0x40000151, red = 0x40000156;
                RecallStart(20, blue, 15);
                RecallStart(24, red, 20);
                RecallEnd(28, blue, blueTeam: true);
                RecallEnd(28, red, blueTeam: false);
                RecallStart(60, blue, 15);
                Packet(b, 61, 1, 45, blue, Convert.FromHexString("62918bdb3a63b3be8b8bb33adb6a"), 61);
                Packet(b, 61, 1, 729, blue, new byte[] { 0x25, 0x12, 0, 0 }, 61);
                Packet(b, 61, 1, 1025, blue, new byte[] { 0xf4 }, 61);

                RecallStart(80, blue, 15);
                RecallEnd(88, blue, blueTeam: true, extraOffset: .5f);
                RecallStart(100, blue, 15);
                RecallEnd(108, blue, blueTeam: false); // Wrong side's transition.
                RecallStart(120, blue, 15);
                RecallEnd(128, blue, blueTeam: true, fountain: false);
                RecallStart(150, blue, 15); // No end signal.

                void RecallStart(float time, uint player, int size)
                {
                    Packet(b, time, 1, 1025, player, new byte[size], time);
                    Packet(b, time, 1, 45, player, Convert.FromHexString("62916365c2b3db7b8b8bb33adb6a"), time);
                    Packet(b, time, 1, 1143, player, new byte[] { 0x88, 0x39, 0xf1 }, time);
                }

                void RecallEnd(float time, uint player, bool blueTeam, float extraOffset = 0, bool fountain = true)
                {
                    Packet(b, time, 1, 45, player, Convert.FromHexString("622963e86d3cc263abf38b8bb33adb6a"), time);
                    Packet(b, time, 1, 714, player, Convert.FromHexString(blueTeam
                        ? "e752f85baebef8f8f8f8f8f89cbe"
                        : "e752f8cf0395f8f8f8f8f8750395"), time + extraOffset);
                    short x = fountain ? (short)(blueTeam ? -3482 : 3491) : (short)-1179;
                    short z = fountain ? (short)(blueTeam ? -3475 : 3489) : (short)-206;
                    MovementPoint(b, time + .05f, player, x, z);
                }
            }
            if (championTeleports)
            {
                const uint blue = 0x40000151, red = 0x40000156;
                TeleportCast(20, blue);
                TeleportCast(20, red);
                TeleportLaunch(23, blue);
                TeleportLaunch(23, red);
                TeleportArrival(25, blue);
                TeleportArrival(25, blue); // The same-clock signals can be repeated.
                TeleportArrival(26, red);

                TeleportCast(40, blue);
                TeleportLaunch(43, blue, token: 2);
                TeleportArrival(45, blue);
                TeleportCast(60, blue);
                TeleportLaunch(63, blue);
                TeleportArrival(65, blue, extraOffset: .5f);
                TeleportCast(80, blue);
                TeleportArrival(85, blue); // No travel start.
                TeleportCast(100, blue);
                TeleportLaunch(103, blue); // No arrival.

                void TeleportVector(float time, uint player, byte token)
                {
                    byte[] data = Convert.FromHexString("a5000000000000000000000000cd7f7f90");
                    data[1] = token;
                    Packet(b, time, 1, 111, player, data, time);
                }

                void TeleportCast(float time, uint player)
                {
                    Packet(b, time, 1, 875, player,
                        Convert.FromHexString("a5040f1b8fd40258026ead4e5739b84a1b1b0258074a4efafdf9f9c8"), time);
                    Packet(b, time, 1, 1025, player, new byte[27], time);
                    TeleportVector(time, player, 1);
                }

                void TeleportLaunch(float time, uint player, byte token = 1)
                {
                    Packet(b, time, 1, 978, player, new byte[] { 0x18 }, time);
                    Packet(b, time, 1, 607, player, new byte[] { 0xdb }, time);
                    Packet(b, time, 1, 356, player, new byte[] { 0x5e }, time);
                    TeleportVector(time, player, token);
                }

                void TeleportArrival(float time, uint player, float extraOffset = 0)
                {
                    Packet(b, time, 1, 978, player, new byte[] { 0x19 }, time);
                    Packet(b, time, 1, 607, player, new byte[] { 0xda }, time);
                    Packet(b, time, 1, 356, player, new byte[] { 0x5f }, time);
                    Packet(b, time, 1, 1025, player, new byte[] { 0xf4 }, time + extraOffset);
                }
            }
        }
        Chunk(w,1,game.ToArray(),compressed);
        if (structures)
        {
            using var snapshot = new MemoryStream();
            using (var b = new BinaryWriter(snapshot, Encoding.UTF8, true))
            {
                Packet(b, 60, 1, 66, inhibitor, new byte[] { 0x77, 0xdb });
                Packet(b, 60, 1, 66, nexus, new byte[] { 0x77, 0xdb });
                Packet(b, 60, 1, 66, turret, new byte[] { 0x77, 0xdb });
                Packet(b, 60, 1, 944, turret, Convert.FromHexString("b1584c7aad70737317ec7373"));
            }
            Chunk(w, 2, snapshot.ToArray(), compressed);
            using var destruction = new MemoryStream();
            using (var b = new BinaryWriter(destruction, Encoding.UTF8, true))
            {
                Packet(b, 61, 1, 530, 0x40000156, Convert.FromHexString("0000000000000000c8d151712500000000"));
                Packet(b, 62, 1, 530, turret, Convert.FromHexString("00000000000000000056d151e82500000000"));
                Packet(b, 63, 1, 530, 0x40000156, Convert.FromHexString("0000000000000000c8d151e82500000000")); // Same team.
                Packet(b, 64, 1, 530, 0x40000156, Convert.FromHexString("0000000000000000ced151712500000000")); // Different target.
                Packet(b, 65, 1, 530, 0x40000156, Convert.FromHexString("0000000000000000c8d151ff2500000000")); // Unresolved source.
                Packet(b, 66, 1, 530, 0x40000151, Convert.FromHexString("0000000000000000ced151cd2500000000")); // Ninth champion.
                Packet(b, 67, 1, 530, 0x40000151, Convert.FromHexString("0000000000000000ced1513b2500000000")); // Unresolved source, formerly misattributed.
                byte[] secondPlate = Convert.FromHexString("5f87b31d881531f1f1a1e48ffd158f439c");
                byte[] finalPlate = Convert.FromHexString("5dec243a5a382c001c2c3816161a7a1438");
                PlatePair(70, 71, Convert.FromHexString("5dec5a9a2c141c38383a1630521430202a"),
                    Convert.FromHexString("5ca53c5a758d475aeb2e47d0a675515245"));
                Packet(b, 80, 1, 1182, turret, secondPlate, 81);
                Packet(b, 80, 1, 410, turret, secondPlate, 82); // Separate tick.
                PlatePair(90, 91, secondPlate, secondPlate);
                PlatePair(90, 91, Convert.FromHexString("5ca5e85a758d475aeb2e47d0a675515245"),
                    Convert.FromHexString("5f87b3d7881531f1f1a1e48ffd158f439c"));
                PlatePair(95, 96, Convert.FromHexString("5ca5e55a758d475aeb2e47d0a675515245"),
                    Convert.FromHexString("5ca5e55a758d475aeb2e47d0a675515245"));
                PlatePair(98, 99, finalPlate, finalPlate); // No destruction in this frame.
                PlatePair(100, 101, finalPlate, finalPlate);
                Packet(b, 100, 1, 172, turret, StructureAnnouncement(0x34), 101);
                Packet(b, 100, 1, 172, turret, StructureAnnouncement(0xb4), 101);
                Packet(b, 100, 1, 557, turret, new byte[33], 101);
                Packet(b, 110, 1, 172, inhibitor, StructureAnnouncement(0x36), 111);
                Packet(b, 110, 1, 947, inhibitor, new byte[] { 0x80 }, 111);
                Packet(b, 110, 1, 47, inhibitor, new byte[5], 112); // Separate tick.
                Packet(b, 120, 1, 947, inhibitor, new byte[] { 0x80 });
                Packet(b, 120, 1, 172, inhibitor, StructureAnnouncement(0x36));
                Packet(b, 120, 1, 47, inhibitor, new byte[5]);
                Packet(b, 359, 1, 172, nexus, StructureAnnouncement(0xf1));
                Packet(b, 359, 1, 47, nexus, new byte[3]);

                void PlatePair(float time, float extra, byte[] first, byte[] second)
                {
                    Packet(b, time, 1, 1182, turret, first, extra);
                    Packet(b, time, 1, 410, turret, second, extra);
                }
            }
            Chunk(w, 1, destruction.ToArray(), compressed);
        }
        w.Write(new byte[256]);
        byte[] meta=JsonSerializer.SerializeToUtf8Bytes(new {gameLength=360000,statsJson=JsonSerializer.Serialize(Champions.Select((c,i)=>new {SKIN=c,TEAM=i<5?100:200,WARD_PLACED=i==0?1:0,WARD_PLACED_DETECTOR=0}))});
        w.Write(meta);w.Write(meta.Length);
    }
    private static byte[] StructureAnnouncement(byte type)
    {
        var payload = new byte[116];
        payload[1] = type;
        Convert.FromHexString("5b767676767676767601010101").CopyTo(payload, 2);
        return payload;
    }

    private static void MovementPoint(BinaryWriter writer, float time, uint player, short x, short z)
    {
        using var path = new MemoryStream();
        using (var points = new BinaryWriter(path, Encoding.UTF8, true))
        {
            points.Write((ushort)2);
            points.Write(player);
            points.Write(0f);
            points.Write(x);
            points.Write(z);
        }
        Packet(writer, time, 2, 96, player, EncodeMovement(path.ToArray()));
    }

    private static byte[] EncodeMovement(byte[] body)
    {
        var movement = new byte[body.Length + 3];
        Array.Fill(movement, (byte)255);
        for (int i = 0; i < body.Length; i++)
        {
            int source = i % 2 == 0 ? i / 2 : body.Length - 1 - i / 2;
            movement[3 + i] = unchecked((byte)(body[source] + 0x97));
        }
        return movement;
    }

    internal static byte[] Packet309Payload(float clock)
    {
        var payload = Enumerable.Repeat((byte)0x55, 20).ToArray();
        payload[0] = 0x88; payload[1] = 0x18;
        var raw = BitConverter.GetBytes(clock);
        if (!BitConverter.IsLittleEndian) Array.Reverse(raw);
        for (int i = 0; i < 4; i++) payload[i + 2] = unchecked((byte)(raw[i] + 0x7e));
        return payload;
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
