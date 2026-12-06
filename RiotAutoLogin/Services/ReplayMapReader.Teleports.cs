using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private static readonly byte[] TeleportCastTail =
        Convert.FromHexString("0f1b8fd40258026ead4e5739b84a1b1b0258074a4efafdf9f9c8");
    private static readonly byte[] TeleportVectorTail = Convert.FromHexString("cd7f7f90");

    [Flags]
    private enum TeleportSignal
    {
        None = 0,
        Cast = 1,
        ChannelState = 2,
        LaunchA = 4,
        LaunchB = 8,
        LaunchC = 16,
        ArrivalA = 32,
        ArrivalB = 64,
        ArrivalC = 128,
        ChannelCleared = 256,
    }

    private enum TeleportEdge { Cast, Launch, Arrival, Unconfirmed }

    private readonly record struct TeleportToken(ulong First, uint Last);

    private sealed class TeleportFrame
    {
        internal TeleportSignal Flags;
        internal TeleportToken? Token;
        internal bool ConflictingToken;
    }

    private static bool IsTeleportSignal(int packet, int size) =>
        packet switch
        {
            875 => size == 28,
            111 => size == 17,
            1025 => size is 1 or 27,
            978 or 607 or 356 => size == 1,
            _ => false
        };

    private static void ReadTeleportSignal(int packet, ReadOnlySpan<byte> payload, Clock clock,
        int player, Dictionary<(Clock At, int Player), TeleportFrame> frames)
    {
        TeleportToken? token = null;
        TeleportSignal signal = packet switch
        {
            875 when payload[0] == 0xa5 && payload[1] is 0 or 2 or 4 or 6 &&
                payload[2..].SequenceEqual(TeleportCastTail) => TeleportSignal.Cast,
            1025 when payload.Length == 27 => TeleportSignal.ChannelState,
            1025 when payload[0] == 0xf4 => TeleportSignal.ChannelCleared,
            978 when payload[0] == 0x18 => TeleportSignal.LaunchA,
            607 when payload[0] == 0xdb => TeleportSignal.LaunchB,
            356 when payload[0] == 0x5e => TeleportSignal.LaunchC,
            978 when payload[0] == 0x19 => TeleportSignal.ArrivalA,
            607 when payload[0] == 0xda => TeleportSignal.ArrivalB,
            356 when payload[0] == 0x5f => TeleportSignal.ArrivalC,
            _ => TeleportSignal.None
        };
        if (packet == 111 && payload[13..].SequenceEqual(TeleportVectorTail))
        {
            // The token repeats at cast and launch. Its numeric fields are opaque.
            token = new(BinaryPrimitives.ReadUInt64LittleEndian(payload[1..9]),
                BinaryPrimitives.ReadUInt32LittleEndian(payload[9..13]));
        }

        if (signal == TeleportSignal.None && token == null) return;
        var key = (clock, player);
        if (!frames.TryGetValue(key, out var frame)) frames.Add(key, frame = new());
        frame.Flags |= signal;
        if (token != null)
        {
            frame.ConflictingToken |= frame.Token != null && frame.Token != token;
            frame.Token = token;
        }
    }

    private static void CollectTeleportEdges(Dictionary<(Clock At, int Player), TeleportFrame> frames,
        List<(Clock At, int Player, TeleportEdge Edge, TeleportToken? Token)> edges)
    {
        const TeleportSignal launch = TeleportSignal.LaunchA | TeleportSignal.LaunchB | TeleportSignal.LaunchC;
        const TeleportSignal arrival = TeleportSignal.ArrivalA | TeleportSignal.ArrivalB | TeleportSignal.ArrivalC;
        foreach (var (key, frame) in frames)
        {
            bool castCue = frame.Flags.HasFlag(TeleportSignal.Cast);
            bool launchCue = frame.Flags.HasFlag(launch);
            bool arrivalCue = frame.Flags.HasFlag(arrival | TeleportSignal.ChannelCleared);
            if (!castCue && !launchCue && !arrivalCue) continue;

            TeleportEdge edge = TeleportEdge.Unconfirmed;
            if (castCue && !launchCue && !arrivalCue && frame.Flags.HasFlag(TeleportSignal.ChannelState) &&
                frame.Token != null && !frame.ConflictingToken)
                edge = TeleportEdge.Cast;
            else if (launchCue && !castCue && !arrivalCue && frame.Token != null && !frame.ConflictingToken)
                edge = TeleportEdge.Launch;
            else if (arrivalCue && !castCue && !launchCue)
                edge = TeleportEdge.Arrival;
            edges.Add((key.At, key.Player, edge, frame.Token));
        }
    }

    private static void AddTeleports(Match match,
        List<(Clock At, int Player, TeleportEdge Edge, TeleportToken? Token)> edges)
    {
        foreach (var playerEdges in edges.GroupBy(entry => entry.Player))
        {
            (Clock At, TeleportToken? Token)? cast = null;
            Clock? launch = null;
            foreach (var edge in playerEdges.OrderBy(e => e.At.Time).ThenBy(e => e.At.Extra))
            {
                if (edge.Edge == TeleportEdge.Cast)
                {
                    cast = (edge.At, edge.Token);
                    launch = null;
                    continue;
                }

                if (cast is not { } start) continue;
                double elapsed = edge.At.Time - start.At.Time;
                double extraElapsed = (double)edge.At.Extra - start.At.Extra;
                bool clocksAgree = Math.Abs(elapsed - extraElapsed) <= 0.01;
                if (clocksAgree && edge.Edge == TeleportEdge.Launch && launch == null &&
                    edge.Token == start.Token && Math.Abs(elapsed - 3) <= 0.075)
                {
                    launch = edge.At;
                    continue;
                }

                if (clocksAgree && edge.Edge == TeleportEdge.Arrival && launch is Clock travel &&
                    edge.At.Time > travel.Time && edge.At.Time - travel.Time <= 8.1)
                    match.ChampionStates.Add(new(edge.Player, start.At.Time, ReplayChampionStatusKind.Teleport,
                        edge.At.Time, ReplaySource.Rofl, ReplayEvidence.Corroborated, ChannelEnd: travel.Time));
                cast = null;
                launch = null;
            }
        }
    }
}
