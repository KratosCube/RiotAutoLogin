using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private const uint FirstStaticStructure = 0x4000012b;
    private const uint EndStaticStructureRange = 0x40000151;

    // 944 position words use their own byte substitution and big-endian floats.
    private static readonly byte[] SnapshotPositionCodec = Convert.FromHexString(
        "8552106b1b5f4bd835231a9ca3adba886563f4bd6013d9435431623e478001e9" +
        "a9b78705fbb40fe6d303c0e0bbee96f97fcdbe69f8d0aa90095ae2eaaf8ae1f6" +
        "bf297cdc0a4851c82a79ce385564c3a82b9715fd994c8c206f047dc1160da41f" +
        "944ea0c6f0ffab11a522868b767208b1d26134002d7e6ad52ce41893e73002c5" +
        "8198ca4933739b66b5d7a7567aebe58f77dbfe68ef07b84ad45d3250f59dd112" +
        "700cae5c0b4fdff18919c24014426e5382582eac417b4d8e25ec6c741c0ed68d" +
        "443c92b95b2fc9f31dcba6f7b028461724f2363a9e453ba12671b23978dd753d" +
        "916d9acf831ebca2e8b3579506b667dae3ccc437fc59849f27c7ed3f5efa21de");

    internal static bool IsStaticStructureAddress(uint entity) =>
        entity is >= FirstStaticStructure and < EndStaticStructureRange;

    internal static bool IsStructureGeometryAddress(uint entity) =>
        entity is >= EndStaticStructureRange and < 0x41000000;

    private static bool IsStructurePacket(int kind, int packet, int size, uint entity, double time)
    {
        if (IsStaticStructureAddress(entity))
            return kind == 2 ? packet is 66 or 944 or 947 or 1012 : packet is 47 or 172 or 557 or 947;
        return kind == 2 && time == 0 && IsStructureGeometryAddress(entity) &&
            (packet == 187 && size == 68 || packet == 944 && size == 12);
    }

    [Flags]
    private enum StructureSignal
    {
        None = 0, TurretAnnouncement = 1, InhibitorAnnouncement = 2, NexusAnnouncement = 4,
        TurretCompanion = 8, BuildingCompanion = 16, InhibitorDown = 32
    }

    private sealed class StructureTrace
    {
        private readonly Dictionary<uint, ReplayStructureKind> initialTurrets = new();
        private readonly Dictionary<uint, Position?> initialPositions = new();
        private readonly Dictionary<uint, int> nexusGeometryTeams = new();
        private readonly HashSet<uint> initialShortObjects = new();
        private readonly HashSet<uint> initialInhibitors = new();
        private readonly Dictionary<uint, (double Time, int Team)> initialView = new();
        private readonly Dictionary<(uint Entity, Clock At), StructureSignal> frames = new();

        internal void Read(int kind, int packet, uint entity, Clock at, ReadOnlySpan<byte> payload)
        {
            if (kind == 2)
            {
                ReadSnapshot(packet, entity, at.Time, payload);
                return;
            }

            var signal = packet switch
            {
                172 => ReadAnnouncement(payload),
                557 when payload.Length is >= 29 and <= 33 => StructureSignal.TurretCompanion,
                47 when payload.Length is >= 3 and <= 6 => StructureSignal.BuildingCompanion,
                947 when payload.Length == 1 && payload[0] == 0x80 => StructureSignal.InhibitorDown,
                _ => StructureSignal.None
            };
            if (signal == StructureSignal.None) return;
            var key = (entity, at);
            frames[key] = frames.GetValueOrDefault(key) | signal;
        }

        private void ReadSnapshot(int packet, uint entity, double time, ReadOnlySpan<byte> payload)
        {
            if (time == 0)
            {
                if (packet == 944 && payload.Length == 12 && ReadSnapshotPosition(payload) is { } point &&
                    !initialPositions.TryAdd(entity, point) && initialPositions[entity] != point)
                    initialPositions[entity] = null;
                if (packet == 187 && NexusGeometryTeam(payload) is int nexusTeam &&
                    !nexusGeometryTeams.TryAdd(entity, nexusTeam) && nexusGeometryTeams[entity] != nexusTeam)
                    nexusGeometryTeams[entity] = 0;
            }

            if (!IsStaticStructureAddress(entity)) return;
            if (time == 0)
            {
                if (packet == 1012 && payload.SequenceEqual(new byte[] { 0xbe, 0x71, 0xa6 }))
                    initialShortObjects.Add(entity);
                if (packet == 947 && payload.Length == 1 && payload[0] == 0x91)
                    initialInhibitors.Add(entity);
                if (packet == 1012 && TurretKind(payload) is { } turret)
                    initialTurrets.TryAdd(entity, turret);
            }

            // Inhibitors and nexuses get their initial team visibility by the first
            // positive keyframe. Later visibility can include both teams.
            if (time > 61 || packet != 66 || payload.Length != 2 || payload[0] != 0x77) return;
            int team = payload[1] switch { 0x8f => 100, 0xdb => 200, _ => 0 };
            if (team == 0) return;
            if (!initialView.TryGetValue(entity, out var current) || time < current.Time)
                initialView[entity] = (time, team);
            else if (time == current.Time && team != current.Team)
                initialView[entity] = (time, 0);
        }

        private static Position? ReadSnapshotPosition(ReadOnlySpan<byte> payload)
        {
            var tail = payload[^8..];
            Span<byte> coordinates = stackalloc byte[8];
            for (int i = 0; i < coordinates.Length; i++)
                coordinates[i] = SnapshotPositionCodec[tail[i]];
            var point = new Position(
                BinaryPrimitives.ReadSingleBigEndian(coordinates),
                BinaryPrimitives.ReadSingleBigEndian(coordinates[4..]));
            return point.Valid ? point : null;
        }

        private static int? NexusGeometryTeam(ReadOnlySpan<byte> payload)
        {
            if (payload.Length != 68 || payload[0] != 0xcc) return null;
            var signature = payload.Slice(29, 12);
            if (signature.SequenceEqual(new byte[] { 0xc9, 0xe6, 0x46, 0xb9, 0xed, 0x0c, 0xeb, 0xeb, 0xc9, 0xaa, 0xfc, 0x03 }))
                return 100;
            if (signature.SequenceEqual(new byte[] { 0xcd, 0xdd, 0x9e, 0xeb, 0xed, 0x0c, 0xeb, 0xeb, 0xcd, 0xdd, 0xde, 0xeb }))
                return 200;
            return null;
        }

        private static ReplayStructureKind? TurretKind(ReadOnlySpan<byte> payload)
        {
            if (payload.Length != 41 || payload[0] != 0xbf || payload[1] != 0x74 || payload[2] != 0xf5)
                return null;
            return (payload[3], payload[4], payload[5]) switch
            {
                (0x89, 0x74, 0xad) => ReplayStructureKind.OuterTurret,
                (0xed, 0x02, 0x4d) => ReplayStructureKind.InnerTurret,
                (0xef, 0x03, 0x4d) => ReplayStructureKind.BaseTurret,
                (0xfd, 0x2a, 0x4d) => ReplayStructureKind.NexusTurret,
                (0x76, 0x72, 0xad) => ReplayStructureKind.FountainTurret,
                _ => null
            };
        }

        private static StructureSignal ReadAnnouncement(ReadOnlySpan<byte> payload)
        {
            if (payload.Length != 116 ||
                !payload.Slice(2, 13).SequenceEqual(new byte[] {
                    0x5b, 0x76, 0x76, 0x76, 0x76, 0x76, 0x76, 0x76, 0x76, 1, 1, 1, 1 }))
                return StructureSignal.None;
            return payload[1] switch
            {
                0xb4 or 0x34 => StructureSignal.TurretAnnouncement,
                0x36 => StructureSignal.InhibitorAnnouncement,
                0xf1 => StructureSignal.NexusAnnouncement,
                _ => StructureSignal.None
            };
        }

        private ReplayStructureKind? Classify(uint entity, StructureSignal signal)
        {
            const StructureSignal turret = StructureSignal.TurretAnnouncement | StructureSignal.TurretCompanion;
            const StructureSignal inhibitor = StructureSignal.InhibitorAnnouncement | StructureSignal.InhibitorDown |
                StructureSignal.BuildingCompanion;
            const StructureSignal nexus = StructureSignal.NexusAnnouncement | StructureSignal.BuildingCompanion;

            if ((signal & turret) == turret && initialTurrets.TryGetValue(entity, out var kind) &&
                kind != ReplayStructureKind.FountainTurret)
                return kind;
            if (!initialShortObjects.Contains(entity)) return null;
            if (initialInhibitors.Contains(entity))
                return (signal & inhibitor) == inhibitor ? ReplayStructureKind.Inhibitor : null;
            return (signal & nexus) == nexus ? ReplayStructureKind.Nexus : null;
        }

        internal void AddObservations(Match result)
        {
            foreach (var (entity, kind) in initialTurrets.OrderBy(turret => turret.Key))
            {
                if (initialView.TryGetValue(entity, out var view) && view.Time == 0 && view.Team != 0 &&
                    initialPositions.GetValueOrDefault(entity) is { } point)
                    result.StructureSites.Add(new(entity, kind, view.Team, point));
            }

            // Nexus geometry is published by a separate entity from the
            // destruction target. A single observed site identifies each team.
            foreach (var group in nexusGeometryTeams.Where(e => e.Value != 0).GroupBy(e => e.Value))
            {
                if (group.Count() != 1) continue;
                uint entity = group.Single().Key;
                if (initialPositions.GetValueOrDefault(entity) is { } point)
                    result.StructureSites.Add(new(entity, ReplayStructureKind.Nexus, group.Key, point));
            }

            var emitted = new HashSet<(uint Entity, double Time)>();
            foreach (var ((entity, at), signal) in frames.OrderBy(f => f.Key.At.Time))
            {
                if (Classify(entity, signal) is not { } kind ||
                    !initialView.TryGetValue(entity, out var view) || view.Team == 0 ||
                    !emitted.Add((entity, at.Time))) continue;
                result.StructureDestructions.Add(new(entity, kind, view.Team, at.Time));
            }
        }
    }
}
