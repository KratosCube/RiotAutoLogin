using System;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal sealed record ReplaySavedGame(PerformanceMatch Match,PerformanceTimeline? Timeline);
internal static class ReplayMapSource
{
    // A filename alone must never attach another game's API events. All saved
    // context checks remain mandatory; failed associations just stay local.
    internal static ReplaySavedGame? FindSaved(PerformanceMatch replay,IEnumerable<ReplaySavedGame> saved)
    {
        if(replay.Players.Count!=10||!ReplayMapFiles.HasMatchName(replay.Id))return null;
        return saved.FirstOrDefault(c=>string.Equals(c.Match.Id,replay.Id,StringComparison.OrdinalIgnoreCase)&&
            c.Match.Map is null or 11&&Math.Abs(c.Match.Seconds-replay.Seconds)<=15&&
            c.Match.Players.Count==10&&replay.Players.All(p=>c.Match.Players.Count(q=>q.Team==p.Team&&ReplayMapReader.NameKey(q.Champion)==ReplayMapReader.NameKey(p.Champion))==1));
    }
}
