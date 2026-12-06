using System;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    [Flags]
    private enum RecallSignal
    {
        None = 0,
        StartCue = 1,
        EndCue = 2,
        InterruptCue = 4,
        Cast = 8,
        NormalChannel = 16,
        ShortChannel = 32,
        FountainTransition = 64,
        ChannelCleared = 128,
        CastStopped = 256,
    }

    private enum RecallEdge { Unconfirmed, NormalStart, ShortStart, Completed, Interrupted }

    private static readonly byte[][] RecallStarts = DecodeSignatures(
        "62916365c2b3db7b8b8bb33adb6a", "602029c671fdd4d1060613711311", "6325630f775f7f2767675f5b7f93");
    private static readonly byte[][] RecallEnds = DecodeSignatures(
        "632163fb6b3777634fbb67675f5b7f93", "60b629c671f9d47406a213d113c65fc7", "622963e86d3cc263abf38b8bb33adb6a");
    private static readonly byte[][] RecallInterrupts = DecodeSignatures(
        "62918bdb3a63b3be8b8bb33adb6a", "602029137171d4d406c6130613cf", "6325677f5b635f1b67675f5b7f93");
    private static readonly byte[] BlueRecallTransition = Convert.FromHexString("e752f85baebef8f8f8f8f8f89cbe");
    private static readonly byte[] RedRecallTransition = Convert.FromHexString("e752f8cf0395f8f8f8f8f8750395");

    private static byte[][] DecodeSignatures(params string[] hex) =>
        hex.Select(Convert.FromHexString).ToArray();

    private static bool IsRecallSignal(int packet, int size) =>
        packet switch
        {
            45 => size is 14 or 16,
            1143 => size == 3,
            1025 => size is 1 or 15 or 20,
            714 => size == 14,
            729 => size == 4,
            _ => false
        };

    private static RecallSignal ClassifyRecallSignal(int packet, ReadOnlySpan<byte> payload, int team)
    {
        switch (packet)
        {
            case 45:
                if (payload.Length == 16)
                {
                    foreach (var signature in RecallEnds)
                        if (payload.SequenceEqual(signature)) return RecallSignal.EndCue;
                    break;
                }
                foreach (var signature in RecallStarts)
                    if (payload.SequenceEqual(signature)) return RecallSignal.StartCue;
                foreach (var signature in RecallInterrupts)
                    if (payload.SequenceEqual(signature)) return RecallSignal.InterruptCue;
                break;
            case 1143:
                if (payload[0] is 0x08 or 0x88 or 0xc8 && payload[1] is 0x38 or 0x39 && payload[2] == 0xf1)
                    return RecallSignal.Cast;
                break;
            case 1025:
                return payload.Length switch
                {
                    15 => RecallSignal.NormalChannel,
                    20 => RecallSignal.ShortChannel,
                    1 when payload[0] == 0xf4 => RecallSignal.ChannelCleared,
                    _ => RecallSignal.None
                };
            case 714:
                if (payload.SequenceEqual(team == 100 ? BlueRecallTransition : RedRecallTransition))
                    return RecallSignal.FountainTransition;
                break;
            case 729:
                if ((payload[0] == 0xa5 && payload[1] is 0x10 or 0x13) ||
                    (payload[0] == 0x25 && payload[1] is 0x12 or 0x13))
                    return RecallSignal.CastStopped;
                break;
        }
        return RecallSignal.None;
    }

    private static void CollectRecallEdges(Dictionary<(Clock At, int Player), RecallSignal> signals,
        List<(Clock At, int Player, RecallEdge Edge)> edges)
    {
        const RecallSignal cueMask = RecallSignal.StartCue | RecallSignal.EndCue | RecallSignal.InterruptCue;
        const RecallSignal channelMask = RecallSignal.NormalChannel | RecallSignal.ShortChannel;
        foreach (var (key, flags) in signals)
        {
            var cue = flags & cueMask;
            if (cue == RecallSignal.None) continue;

            // Keep an unconfirmed edge so it cannot silently pair a later
            // attempt with an earlier one.
            RecallEdge edge = RecallEdge.Unconfirmed;
            if (cue == RecallSignal.StartCue && flags.HasFlag(RecallSignal.Cast))
            {
                edge = (flags & channelMask) switch
                {
                    RecallSignal.NormalChannel => RecallEdge.NormalStart,
                    RecallSignal.ShortChannel => RecallEdge.ShortStart,
                    _ => RecallEdge.Unconfirmed
                };
            }
            else if (cue == RecallSignal.EndCue && flags.HasFlag(RecallSignal.FountainTransition))
                edge = RecallEdge.Completed;
            else if (cue == RecallSignal.InterruptCue &&
                flags.HasFlag(RecallSignal.CastStopped | RecallSignal.ChannelCleared))
                edge = RecallEdge.Interrupted;

            edges.Add((key.At, key.Player, edge));
        }
    }

    private static void AddChampionRecalls(Match match, List<(Clock At, int Player, RecallEdge Edge)> edges)
    {
        if (edges.Count == 0) return;

        foreach (var playerEdges in edges.GroupBy(entry => entry.Player))
        {
            int player = playerEdges.Key;
            (Clock At, int ExpectedSeconds)? active = null;
            foreach (var (at, _, edge) in playerEdges.OrderBy(e => e.At.Time).ThenBy(e => e.At.Extra))
            {
                if (edge is RecallEdge.NormalStart or RecallEdge.ShortStart)
                {
                    active = (at, edge == RecallEdge.NormalStart ? 8 : 4);
                    continue;
                }

                if (active is not { } start) continue;
                active = null;
                double elapsed = at.Time - start.At.Time;
                double extraElapsed = (double)at.Extra - start.At.Extra;
                if (elapsed <= 0 || Math.Abs(elapsed - extraElapsed) > 0.01) continue;

                ReplayChampionStatusKind kind;
                if (edge == RecallEdge.Completed &&
                    Math.Abs(elapsed - start.ExpectedSeconds) <= 0.075 &&
                    HasFountainObservation(match.Players[player], at.Time))
                    kind = ReplayChampionStatusKind.Recall;
                else if (edge == RecallEdge.Interrupted && elapsed < start.ExpectedSeconds + 0.075)
                    kind = ReplayChampionStatusKind.RecallInterrupted;
                else
                    continue;

                match.ChampionStates.Add(new(player, start.At.Time, kind, at.Time,
                    ReplaySource.Rofl, ReplayEvidence.Corroborated));
            }
        }

        match.ChampionStates.Sort((a, b) =>
        {
            int time = a.Time.CompareTo(b.Time);
            return time != 0 ? time : a.Player.CompareTo(b.Player);
        });
    }
}
