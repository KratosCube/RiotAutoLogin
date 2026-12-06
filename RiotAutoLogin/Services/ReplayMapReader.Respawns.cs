using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private static readonly byte[] BlueFountainTail = Convert.FromHexString("e13b6424e1aa2424");
    private static readonly byte[] RedFountainTail = Convert.FromHexString("eb74d024eb749424");

    [Flags]
    private enum RespawnSignal : byte
    {
        Fountain = 1,
        State = 2,
        Update = 4,
        Corroborated = Fountain | State | Update
    }

    private static bool IsRespawnSignal(int packet, int size) =>
        packet switch { 1098 => size is 9 or 13, 415 or 631 => size > 0, _ => false };

    private static void ReadRespawnSignal(BinaryReader reader, int size, int packet, Clock clock,
        int player, int team, Dictionary<(Clock At, int Player), RespawnSignal> signals)
    {
        RespawnSignal signal;
        if (packet == 1098)
        {
            byte header = reader.ReadByte();
            reader.BaseStream.Position += size - 9;
            byte[] tail = reader.ReadBytes(8);
            bool knownHeader = size == 9 ? header == 0x50 : header is 0x56 or 0x5a or 0x5c or 0x5e;
            if (!knownHeader || !tail.AsSpan().SequenceEqual(team == 100 ? BlueFountainTail : RedFountainTail))
                return;
            signal = RespawnSignal.Fountain;
        }
        else
        {
            reader.BaseStream.Position += size;
            signal = packet == 415 ? RespawnSignal.State : RespawnSignal.Update;
        }

        var key = (clock, player);
        signals[key] = signals.GetValueOrDefault(key) | signal;
    }

    private static void AddChampionRespawns(Match match, List<(Clock At, int Player)> markers,
        Dictionary<(Clock At, int Victim), DeathSignals> deathSignals)
    {
        if (markers.Count == 0 || match.ChampionStates.Count == 0) return;

        var deaths = match.ChampionStates
            .Select((state, index) => (state, index))
            .GroupBy(item => (item.state.Player, item.state.Time))
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().index);
        var deathTimes = deathSignals.Where(item => item.Value.HasDeathState)
            .Select(item => (item.Key.Victim, item.Key.At.Time))
            .ToLookup(item => item.Victim, item => item.Time);
        var markersByPlayer = markers.ToLookup(item => item.Player, item => item.At.Time);

        for (int player = 0; player < match.Players.Length; player++)
        {
            double[] times = deathTimes[player].Distinct().OrderBy(time => time).ToArray();
            double[] returns = markersByPlayer[player].OrderBy(time => time).ToArray();
            int marker = 0;
            for (int death = 0; death < times.Length; death++)
            {
                double start = times[death];
                double limit = death + 1 < times.Length ? times[death + 1] : double.PositiveInfinity;
                while (marker < returns.Length && returns[marker] <= start) marker++;
                if (marker == returns.Length || returns[marker] >= limit) continue;

                double time = returns[marker++];
                // Require a unique marker in this death interval. A raw death
                // state also closes the interval when the victim or killer join failed.
                if (marker < returns.Length && returns[marker] < limit) continue;
                if (!deaths.TryGetValue((player, start), out int index) ||
                    !HasFountainObservation(match.Players[player], time)) continue;

                match.ChampionStates[index] = match.ChampionStates[index] with { End = time };
                match.ChampionStates.Add(new(player, time, ReplayChampionStatusKind.Respawn, null,
                    ReplaySource.Rofl, ReplayEvidence.Corroborated));
            }
        }

        match.ChampionStates.Sort((a, b) =>
        {
            int time = a.Time.CompareTo(b.Time);
            return time != 0 ? time : a.Player.CompareTo(b.Player);
        });
    }

    private static bool HasFountainObservation(Player player, double time)
    {
        // Use the first actual sample, never a projected point along a path.
        var samples = player.Samples;
        int lo = 0, hi = samples.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (samples[mid].Time < time) lo = mid + 1;
            else hi = mid;
        }

        var fountain = player.Team == 100 ? new Position(394, 462) : new Position(14340, 14390);
        return lo < samples.Count && samples[lo].Time - time <= 0.1 &&
            samples[lo].Point.Distance(fountain) <= 250;
    }
}
