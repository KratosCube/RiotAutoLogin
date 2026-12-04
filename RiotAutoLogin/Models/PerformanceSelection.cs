using System;
using System.Collections.Generic;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed record PerformanceAccountHistory(string Identity, string Label, PerformanceHistory History);
public sealed record PerformanceImportPage(string Identity, int Count);

// A read-only workspace projection. Persistent histories always keep real Riot match IDs
// and their own account cursor; this combined view is never saved as an account history.
public sealed class PerformanceSelection
{
    public PerformanceMatch[] Games { get; private init; } = Array.Empty<PerformanceMatch>();
    public Dictionary<string, PerformanceTimeline> Timelines { get; private init; } = new();
    public int UniqueMatches => Games.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count();
    public static PerformanceSelection Build(IEnumerable<PerformanceAccountHistory> sources, IReadOnlyDictionary<string, PerformanceTimeline>? availableTimelines = null)
    {
        var all = sources.GroupBy(s => s.Identity, StringComparer.Ordinal).Select(g => g.First()).ToArray();
        var observations = new Dictionary<string, (PerformanceAccountHistory Source, PerformanceMatch Match)>();
        var shared = new Dictionary<string, PerformanceTimeline>(StringComparer.Ordinal);
        if (availableTimelines != null)
            foreach (var pair in availableTimelines.Where(p => p.Value.DetailVersion >= 2)) shared[pair.Key] = pair.Value;
        foreach (var source in all)
        {
            foreach (var pair in source.History.Timelines.Where(p => p.Value.DetailVersion >= 2))
                if (!shared.TryGetValue(pair.Key, out var previousTimeline) || pair.Value.DetailVersion >= previousTimeline.DetailVersion) shared[pair.Key] = pair.Value;
            foreach (var match in source.History.Games.Values)
            {
                string key = match.ReviewKey;
                if (!observations.TryGetValue(key, out var previous) || match.DetailVersion > previous.Match.DetailVersion)
                    observations[key] = (source, match);
            }
        }
        var games = new List<PerformanceMatch>(observations.Count); var timelines = new Dictionary<string, PerformanceTimeline>();
        foreach (var (key, entry) in observations)
        {
            var m = entry.Match;
            games.Add(new PerformanceMatch { Id = m.Id, Started = m.Started, Seconds = m.Seconds, Queue = m.Queue, Patch = m.Patch, Map = m.Map,
                Mode = m.Mode, OwnId = m.OwnId, DetailVersion = m.DetailVersion, Players = m.Players, Objectives = m.Objectives,
                SourceIdentity = entry.Source.Identity, SourceLabel = entry.Source.Label });
            // Legacy lane-only frames belong to their original account perspective.
            if (entry.Source.History.Timelines.TryGetValue(m.Id, out var own) && own.DetailVersion >= 2) timelines[key] = own;
            else if (shared.TryGetValue(m.Id, out var complete)) timelines[key] = complete;
            else if (own != null) timelines[key] = own;
        }
        return new() { Games = games.OrderBy(g => g.Started).ThenBy(g => g.ReviewKey, StringComparer.Ordinal).ToArray(), Timelines = timelines };
    }
    public static PerformanceImportPage[] Plan(IEnumerable<PerformanceAccountHistory> sources, bool older, int start = 0, int budget = 20)
    {
        if (budget is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(budget));
        var eligible = sources.GroupBy(s => s.Identity, StringComparer.Ordinal).Select(g => g.First()).Where(s => !older || !s.History.EndReached).ToArray();
        if (eligible.Length == 0) return Array.Empty<PerformanceImportPage>();
        int count = Math.Min(eligible.Length, budget); start = (start % eligible.Length + eligible.Length) % eligible.Length;
        return Enumerable.Range(0, count).Select(i => new PerformanceImportPage(eligible[(start + i) % eligible.Length].Identity, budget / count + (i < budget % count ? 1 : 0))).ToArray();
    }
}
