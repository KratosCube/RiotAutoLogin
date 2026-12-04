using System;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed record VisionBucket(int Start, int End, int Placed, int Cleared, int? OpponentPlaced, int? OpponentCleared)
{
    public string Label => $"{Clock(Start)}–{Clock(End)}";
    private static string Clock(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";
}
public sealed record VisionObjective(int Seconds, string Objective, int Team, int WindowStart, int Placed, int Cleared, int? OpponentPlaced, int? OpponentCleared)
{
    public string Clock => $"{Seconds / 60:00}:{Seconds % 60:00}";
    public string Window => $"{WindowStart / 60:00}:{WindowStart % 60:00}–{Clock}";
}

// Timeline evidence, never a coverage estimate. Ward events have neither reliable
// map positions nor the identities/lifetimes needed to reconstruct active vision.
public static class VisionReview
{
    public static VisionBucket[] Buckets(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline)
    {
        if (timeline == null || timeline.DetailVersion < 2 || match.Seconds <= 0) return Array.Empty<VisionBucket>();
        var wards = timeline.Plays.Where(e => e.Category == "Vision" && e.Seconds >= 0 && e.Seconds <= match.Seconds).ToArray();
        return Enumerable.Range(0, (int)Math.Ceiling(match.Seconds / 300.0)).Select(index =>
        {
            int start = index * 300, end = Math.Min(start + 300, match.Seconds);
            // A boundary event belongs to the later bin; the final game instant
            // belongs to the final bin, including games ending exactly at 5:00.
            var events = wards.Where(e => e.Seconds >= start && (e.Seconds < end || end == match.Seconds && e.Seconds == end)).ToArray();
            int Count(int actor, string kind) => events.Count(e => e.Actor == actor && e.Kind == kind);
            return new VisionBucket(start, end, Count(player.Id, "WARD_PLACED"), Count(player.Id, "WARD_KILL"),
                opponent == null ? null : Count(opponent.Id, "WARD_PLACED"), opponent == null ? null : Count(opponent.Id, "WARD_KILL"));
        }).ToArray();
    }

    public static VisionObjective[] Objectives(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline)
    {
        if (timeline == null || timeline.DetailVersion < 2) return Array.Empty<VisionObjective>();
        var wards = timeline.Plays.Where(e => e.Category == "Vision").ToArray();
        return timeline.Plays.Where(e => e.Kind == "ELITE_MONSTER_KILL" && e.Seconds >= 0 && e.Seconds <= match.Seconds).OrderBy(e => e.Seconds).Select(e =>
        {
            int start = Math.Max(0, e.Seconds - 90);
            // Strictly preceding events; simultaneous events do not prove setup.
            int Count(int actor, string kind) => wards.Count(w => w.Actor == actor && w.Kind == kind && w.Seconds >= start && w.Seconds < e.Seconds);
            return new VisionObjective(e.Seconds, e.Detail, e.Team, start, Count(player.Id, "WARD_PLACED"), Count(player.Id, "WARD_KILL"),
                opponent == null ? null : Count(opponent.Id, "WARD_PLACED"), opponent == null ? null : Count(opponent.Id, "WARD_KILL"));
        }).ToArray();
    }
}
