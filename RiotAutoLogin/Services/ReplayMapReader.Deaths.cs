using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private sealed class DeathSignals
    {
        internal bool HasDeathState;
        internal int? Killer;
        internal int? DeathCount;
    }

    private static bool IsDeathSignal(int packet, int size) =>
        packet switch { 67 => size == 5, 1183 => size >= 2, 700 => size is >= 2 and <= 5, _ => false };

    private static void ReadDeathSignal(BinaryReader reader, int size, int packet, Clock at, int victim,
        Dictionary<(Clock At, int Victim), DeathSignals> signals)
    {
        if (!signals.TryGetValue((at, victim), out var group))
            signals.Add((at, victim), group = new DeathSignals());

        switch (packet)
        {
            case 67:
                // The four opaque timer bytes are not a decoded duration.
                group.HasDeathState = true;
                reader.BaseStream.Position += size;
                break;
            case 1183:
                reader.BaseStream.Position += size - 2;
                int killer = DecodeKiller(reader.ReadByte(), reader.ReadByte());
                group.Killer = UniqueValue(group.Killer, killer);
                break;
            case 700:
                int count = DecodeDeathCount(reader.ReadBytes(size));
                group.DeathCount = UniqueValue(group.DeathCount, count);
                break;
        }
    }

    // Unknown or conflicting readings invalidate this group. Identical repeats
    // are common and do not produce another event.
    private static int UniqueValue(int? previous, int value) =>
        previous.HasValue && previous.Value != value ? -1 : value;

    private static int DecodeKiller(byte first, byte last)
    {
        if (last != 235) return -1; // Canonical two-byte player ID has second byte 2.
        return first switch
        {
            246 => 0, 209 => 1, 57 => 2, 198 => 3, 60 => 4,
            13 => 5, 66 => 6, 5 => 7, 165 => 8, 37 => 9,
            _ => -1
        };
    }

    private static int DecodeDeathCount(byte[] bytes)
    {
        int flags = bytes[0] | (bytes[1] << 8);
        int kills = flags & 7;
        int deaths = (flags >> 3) & 7;
        int assists = (flags >> 6) & 7;
        // Dynamic fields are stored in K,A,D order. Only the death field is read.
        int deathOffset = 2 + (kills is 1 or 2 or 5 or 6 ? 1 : 0) +
            (assists is 1 or 2 or 3 or 4 ? 1 : 0);
        bool dynamicDeath = deaths is 0 or 1 or 4 or 6;
        if (bytes.Length != deathOffset + (dynamicDeath ? 1 : 0)) return -1;
        if (!dynamicDeath) return deaths switch { 7 => 0, 5 => 1, 2 => 2, _ => -1 };
        return bytes[deathOffset] switch
        {
            22 => 3, 203 => 4, 167 => 5, 17 => 6, 31 => 7,
            196 => 8, 132 => 9, 209 => 10, 128 => 11, 170 => 12,
            _ => -1
        };
    }

    private static void AddChampionDeaths(Match match, Dictionary<(Clock At, int Victim), DeathSignals> signals)
    {
        var candidates = signals.Where(item =>
            item.Value is { HasDeathState: true, DeathCount: > 0, Killer: >= 0 } &&
            match.Players[item.Key.Victim].Team != match.Players[item.Value.Killer!.Value].Team)
            .GroupBy(item => (item.Key.Victim, Count: item.Value.DeathCount!.Value));
        var deathsByPlayer = new int[match.Players.Length];
        foreach (var group in candidates.Where(group => group.Count() == 1)
            .Select(group => group.Single()).OrderBy(item => item.Key.At.Time))
        {
            var (clock, victim) = group.Key;
            // Stop advancing this player's count when an earlier death could
            // not be identified. Do not assign later ambiguous deaths by time.
            if (group.Value.DeathCount != deathsByPlayer[victim] + 1) continue;
            deathsByPlayer[victim]++;
            match.ChampionStates.Add(new(victim, clock.Time, ReplayChampionStatusKind.Death,
                null, ReplaySource.Rofl, ReplayEvidence.Corroborated, group.Value.Killer));
        }
    }
}
