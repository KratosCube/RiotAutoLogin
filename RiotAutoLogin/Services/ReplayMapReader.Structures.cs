using System;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private const uint FirstStaticStructure = 0x4000012b;
    private const uint EndStaticStructureRange = 0x40000151;

    internal static bool IsStaticStructureAddress(uint entity) =>
        entity is >= FirstStaticStructure and < EndStaticStructureRange;

    [Flags]
    private enum StructureSignal
    {
        None = 0, TurretAnnouncement = 1, InhibitorAnnouncement = 2, NexusAnnouncement = 4,
        TurretCompanion = 8, BuildingCompanion = 16, InhibitorDown = 32
    }

    private sealed class StructureTrace
    {
        private readonly Dictionary<uint, ReplayStructureKind> initialTurrets = new();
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

            if ((signal & turret) == turret && initialTurrets.TryGetValue(entity, out var kind))
                return kind;
            if (!initialShortObjects.Contains(entity)) return null;
            if (initialInhibitors.Contains(entity))
                return (signal & inhibitor) == inhibitor ? ReplayStructureKind.Inhibitor : null;
            return (signal & nexus) == nexus ? ReplayStructureKind.Nexus : null;
        }

        internal void AddDestructions(Match result)
        {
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
