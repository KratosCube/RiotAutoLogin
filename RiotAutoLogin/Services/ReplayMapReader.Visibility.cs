using System;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    // First-name selector and encoded BlueTrinket literal. This layout
    // appeared once in the validation set. Other variants remain unknown.
    private static readonly byte[] FarsightWardName = Convert.FromHexString("6cd7ee2cca0ac60cb71fca8e");

    private readonly record struct VisibilitySignal(Clock At, int ViewerTeam, bool Visible);

    private static void ReadVisibility(Clock at, int packet, ReadOnlySpan<byte> payload, uint entity,
        Dictionary<uint, List<VisibilitySignal>> signals)
    {
        if (payload[0] != 0x77) return;
        int viewerTeam = payload[1] switch { 0x8f => 100, 0xdb => 200, _ => 0 };
        if (viewerTeam == 0) return;

        if (!signals.TryGetValue(entity, out var trace)) signals.Add(entity, trace = new());
        trace.Add(new(at, viewerTeam, packet == 66));
    }

    private static ReplayVisibilityChange[] EnemyVisibilityFor(List<VisibilitySignal>? signals,
        int ownTeam, double start, double end, Clock? wardCreation = null)
    {
        if (signals == null) return Array.Empty<ReplayVisibilityChange>();
        if (wardCreation is Clock placement && !signals.Any(s =>
            s.Visible && s.ViewerTeam == ownTeam && s.At == placement))
            return Array.Empty<ReplayVisibilityChange>();

        var changes = new List<ReplayVisibilityChange>();
        // OrderBy is stable. Preserve both states in stream order if an enter
        // and a leave share a tick. The last state is visible to a time query.
        foreach (var s in signals.Where(s => s.ViewerTeam != ownTeam &&
            s.At.Time >= start && s.At.Time <= end).OrderBy(s => s.At.Time))
        {
            if (changes.Count == 0 || changes[^1].Visible != s.Visible)
                changes.Add(new(s.At.Time, s.Visible));
        }
        return changes.ToArray();
    }
}
