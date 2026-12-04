using System;
using System.Collections.Generic;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed record ResourceChange(string Metric, int? PlayerGain, int? OpponentGain, int? Before, int? After)
{
    public int? Change => Before.HasValue && After.HasValue ? After - Before : null;
    private static string Signed(int? n) => n.HasValue ? n.Value.ToString("+0;-0;0") : "—";
    public string PlayerLabel => Signed(PlayerGain);
    public string OpponentLabel => Signed(OpponentGain);
    public string BeforeLabel => Signed(Before);
    public string AfterLabel => Signed(After);
    public string ChangeLabel => Signed(Change);
}
public sealed record ReviewContext(int Start, int End, int? SampleStart, int? SampleEnd, ResourceChange[] Resources,
    string Economy, string Combat, string Objectives, string Vision, string Explanation, bool Sparse);

// Local, descriptive analysis. Events have exact timestamps; resource changes
// are bounded by actual snapshots. A temporal association is not a causal model.
public static class ContextAnalysis
{
    public static string Clock(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";
    private static int? Diff(int? a, int? b) => a.HasValue && b.HasValue ? a.Value - b.Value : null;
    private static ReviewPlayerFrame? Player(ReviewFrame frame, PerformancePlayer? player) => frame.Players.FirstOrDefault(p => p.Id == player?.Id);
    private static int? TeamLead(ReviewFrame frame, int team) => team == 100 ? Diff(frame.BlueGold, frame.RedGold) : team == 200 ? Diff(frame.RedGold, frame.BlueGold) : null;
    private static bool Major(ReviewEvent e) => e.Kind is "ELITE_MONSTER_KILL" or "BUILDING_KILL";
    public static bool Important(ReviewEvent e, PerformancePlayer player, PerformancePlayer? opponent) => Major(e) ||
        e.Kind == "CHAMPION_KILL" && (e.Involves(player.Id) || opponent != null && e.Involves(opponent.Id));
    private static ReviewFrame[] Frames(PerformanceTimeline timeline, int duration) => timeline.Frames.Where(f => f.Seconds >= 0 && f.Seconds <= duration)
        .GroupBy(f => f.Seconds).Select(g => g.First()).OrderBy(f => f.Seconds).ToArray();
    private static ReviewEvent[] Plays(PerformanceTimeline timeline, int duration) => timeline.Plays.Where(p => p.Seconds >= 0 && p.Seconds <= duration)
        .OrderBy(p => p.Seconds).ToArray();

    public static ReviewMoment[] Moments(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline)
    {
        if (timeline == null || timeline.DetailVersion < 2) return Array.Empty<ReviewMoment>();
        var frames = Frames(timeline, match.Seconds); var plays = Plays(timeline, match.Seconds);
        var result = new List<ReviewMoment>();
        void Add(string kind, int start, int end, int at, string title, string detail, int priority) => result.Add(new(at, title, detail)
        { Kind = kind, StartSeconds = Math.Clamp(start, 0, match.Seconds), EndSeconds = Math.Clamp(end, 0, match.Seconds), Priority = priority });
        var death = plays.FirstOrDefault(p => p.Kind == "CHAMPION_KILL" && p.Victim == player.Id);
        if (death != null) Add("Death", death.Seconds - 60, death.Seconds + 60, death.Seconds, "First death", "Open the surrounding fights, purchases and resource changes.", 55);
        var objective = plays.FirstOrDefault(p => p.Kind == "ELITE_MONSTER_KILL" && p.Team == player.Team && (p.Actor == player.Id || p.Assists.Contains(player.Id)));
        if (objective != null) Add("Objective", objective.Seconds - 60, objective.Seconds + 60, objective.Seconds, "Epic monster takedown", objective.Detail.Trim().Replace('_', ' ') + " · listed killer or assistant.", 60);
        var pairs = frames.Zip(frames.Skip(1), (a, b) => (A: a, B: b)).ToArray();
        if (opponent != null)
        {
            var changes = pairs.Select(p => (p.A, p.B, Change: Diff(Diff(Player(p.B, player)?.Gold, Player(p.B, opponent)?.Gold), Diff(Player(p.A, player)?.Gold, Player(p.A, opponent)?.Gold))))
                .Where(p => p.Change.HasValue).ToArray();
            foreach (bool gain in new[] { false, true })
            {
                var chosen = (gain ? changes.Where(p => p.Change >= 200).OrderByDescending(p => p.Change) : changes.Where(p => p.Change <= -100).OrderBy(p => p.Change)).FirstOrDefault();
                if (chosen.A == null) continue;
                int? before = Diff(Player(chosen.A, player)?.Gold, Player(chosen.A, opponent)?.Gold), after = Diff(Player(chosen.B, player)?.Gold, Player(chosen.B, opponent)?.Gold);
                string crossing = before > 0 && after < 0 ? " · lead lost" : before < 0 && after > 0 ? " · lead recovered" : "";
                Add(gain ? "Gold gain" : "Gold setback", chosen.A.Seconds, chosen.B.Seconds, chosen.B.Seconds,
                    gain ? "Largest observed gold gain" : "Largest observed gold setback",
                    $"{chosen.Change:+0;-0;0} gold in your lead over {opponent.Champion}{crossing} · {Clock(chosen.A.Seconds)}–{Clock(chosen.B.Seconds)}.", gain ? 78 : 85);
            }
            // Level milestones are observations, not claims about ability availability.
            var gap = frames.SelectMany(f => new[] { 6, 11, 16 }.Select(level => (Frame: f, Level: level)))
                .FirstOrDefault(p => Player(p.Frame, player)?.Level < p.Level && Player(p.Frame, opponent)?.Level >= p.Level);
            if (gap.Frame != null)
                Add("Level gap", gap.Frame.Seconds - 60, gap.Frame.Seconds + 60, gap.Frame.Seconds, $"Level {gap.Level} gap",
                    $"At this sample {opponent.Champion} was level {Player(gap.Frame, opponent)!.Level}, {player.Champion} level {Player(gap.Frame, player)!.Level}. Inspect XP and fights around it.", 70);
            if (GameplayReview.HasLane(match) && player.Role == opponent.Role && player.Role is "TOP" or "MIDDLE" or "BOTTOM" or "JUNGLE")
            {
                // Comparable 2–4 minute windows only. Do not rank sparse 5-minute gaps as farming failures.
                var farms = new List<(ReviewFrame A, ReviewFrame B, int Own, int Enemy)>();
                for (int i = 0; i < frames.Length; i++)
                {
                    if (frames[i].Seconds < 180) continue;
                    for (int j = i + 1; j < frames.Length && frames[j].Seconds - frames[i].Seconds <= 240; j++)
                    {
                        if (frames[j].Seconds - frames[j - 1].Seconds > 120 || Player(frames[j], player)?.Cs == null || Player(frames[j], opponent)?.Cs == null) break;
                        if (frames[j].Seconds - frames[i].Seconds < 120) continue;
                        int? own = Diff(Player(frames[j], player)?.Cs, Player(frames[i], player)?.Cs), enemy = Diff(Player(frames[j], opponent)?.Cs, Player(frames[i], opponent)?.Cs);
                        if (own is >= 0 and <= 2 && enemy >= 10) farms.Add((frames[i], frames[j], own.Value, enemy.Value));
                    }
                }
                var farm = farms.OrderByDescending(f => (f.Enemy - f.Own) * 60.0 / (f.B.Seconds - f.A.Seconds)).ThenBy(f => f.B.Seconds).FirstOrDefault();
                if (farm.A != null) Add("Farm divergence", farm.A.Seconds, farm.B.Seconds, farm.B.Seconds, "Farming divergence",
                    $"{player.Champion} gained {farm.Own} CS, {opponent.Champion} {farm.Enemy} · {Clock(farm.A.Seconds)}–{Clock(farm.B.Seconds)}. Check fights and objectives; this does not establish missed farm.", 65);
            }
        }
        var teamChange = pairs.Select(p => (p.A, p.B, Change: Diff(TeamLead(p.B, player.Team), TeamLead(p.A, player.Team))))
            .Where(p => p.Change.HasValue && Math.Abs(p.Change.Value) >= 1500).OrderByDescending(p => Math.Abs(p.Change!.Value)).FirstOrDefault();
        if (teamChange.A != null) Add("Team swing", teamChange.A.Seconds, teamChange.B.Seconds, teamChange.B.Seconds, "Largest team gold swing",
            $"Your team's lead changed {teamChange.Change:+0;-0;0} gold · {Clock(teamChange.A.Seconds)}–{Clock(teamChange.B.Seconds)}. Compare this with your own lane lead.", 80);
        foreach (bool lost in new[] { true, false })
        {
            var sequence = plays.Where(p => p.Kind == "CHAMPION_KILL" && (lost ? p.Victim == player.Id : p.Actor == player.Id || p.Assists.Contains(player.Id)))
                .Select(p => (Fight: p, Objective: plays.FirstOrDefault(o => Major(o) && o.Seconds > p.Seconds && o.Seconds - p.Seconds <= 90 &&
                    (lost ? o.Team != 0 && o.Team != player.Team : o.Team == player.Team))))
                .FirstOrDefault(p => p.Objective != null);
            if (sequence.Objective == null) continue;
            Add(lost ? "Death then objective" : "Fight then objective", sequence.Fight.Seconds, sequence.Objective.Seconds, sequence.Fight.Seconds,
                lost ? "Death followed by enemy objective" : "Fight followed by team objective",
                $"{Clock(sequence.Fight.Seconds)} {(lost ? "your death" : "your kill / assist")} → {Clock(sequence.Objective.Seconds)} {sequence.Objective.Detail.Trim().Replace('_', ' ')} ({sequence.Objective.Seconds - sequence.Fight.Seconds} s later). A sequence of events, not proof of causation.", 90);
        }
        return result.DistinctBy(m => (m.Kind, m.StartSeconds, m.EndSeconds)).OrderBy(m => m.Seconds).ThenByDescending(m => m.Priority).Take(10).ToArray();
    }

    public static ReviewEvent[] Events(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline,
        int start, int end, int scope = 0, string category = "")
    {
        if (timeline == null || timeline.DetailVersion < 2) return Array.Empty<ReviewEvent>();
        return Plays(timeline, match.Seconds).Where(p => p.Seconds >= start && p.Seconds <= end &&
            (category.Length == 0 || p.Category == category) && (scope == 2 || p.Involves(player.Id) || opponent != null && p.Involves(opponent.Id) ||
                scope == 0 && (p.Kind == "CHAMPION_KILL" || p.Category == "Objectives"))).ToArray();
    }

    public static ReviewContext Describe(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline, ReviewMoment moment, int padding = 60)
    {
        int start = Math.Clamp(moment.StartSeconds, 0, match.Seconds), end = Math.Clamp(Math.Max(start, moment.EndSeconds), 0, match.Seconds);
        int contextStart = Math.Max(0, start - padding), contextEnd = Math.Min(match.Seconds, end + padding);
        var frames = timeline?.DetailVersion >= 2 ? Frames(timeline, match.Seconds) : Array.Empty<ReviewFrame>();
        // A point moment gets nearby before/after samples. Never invent resource changes across unavailable or distant bounds.
        int requestedStart = start == end ? Math.Max(0, start - 60) : start, requestedEnd = start == end ? Math.Min(match.Seconds, end + 60) : end;
        var a = frames.LastOrDefault(f => f.Seconds <= requestedStart && requestedStart - f.Seconds <= 90);
        var b = frames.FirstOrDefault(f => f.Seconds >= requestedEnd && f.Seconds - requestedEnd <= 90);
        bool available = a != null && b != null && b.Seconds > a.Seconds;
        ResourceChange Row(string metric, Func<ReviewPlayerFrame, int?> value)
        {
            int? At(ReviewFrame? f, PerformancePlayer? p) => f == null || Player(f, p) is not { } sample ? null : value(sample);
            int? p0 = At(available ? a : null, player), p1 = At(available ? b : null, player), e0 = At(available ? a : null, opponent), e1 = At(available ? b : null, opponent);
            return new(metric, Diff(p1, p0), Diff(e1, e0), Diff(p0, e0), Diff(p1, e1));
        }
        var resources = new[] { Row("Gold earned", f => f.Gold), Row("CS", f => f.Cs), Row("XP", f => f.Xp), Row("Level", f => f.Level) };
        var plays = Events(match, player, opponent, timeline, start, end, 2);
        string CombatFor(int id) => $"{plays.Count(p => p.Kind == "CHAMPION_KILL" && p.Actor == id)} / {plays.Count(p => p.Kind == "CHAMPION_KILL" && p.Victim == id)} / {plays.Count(p => p.Kind == "CHAMPION_KILL" && p.Actor != id && p.Victim != id && p.Assists.Contains(id))}";
        string combat = $"{player.Champion}: {CombatFor(player.Id)}" + (opponent == null ? "" : $" · {opponent.Champion}: {CombatFor(opponent.Id)}") + " K / D / A";
        int ownObjectives = plays.Count(p => Major(p) && p.Team == player.Team), enemyObjectives = plays.Count(p => Major(p) && p.Team != 0 && p.Team != player.Team);
        string objectives = $"Your team {ownObjectives} · enemy {enemyObjectives} monster / building takedowns";
        string vision = $"{plays.Count(p => p.Kind == "WARD_PLACED" && p.Actor == player.Id)} wards placed · {plays.Count(p => p.Kind == "WARD_KILL" && p.Actor == player.Id)} cleared by {player.Champion}";
        string economy = available && TeamLead(a!, player.Team) is { } lead0 && TeamLead(b!, player.Team) is { } lead1
            ? $"Your team's gold lead: {lead0:+0;-0;0} → {lead1:+0;-0;0} ({lead1 - lead0:+0;-0;0})" : "Team gold change unavailable for these bounds.";
        var gold = resources[0];
        string explanation = gold.Change.HasValue ? $"{player.Champion} earned {gold.PlayerLabel} gold; {opponent!.Champion} {gold.OpponentLabel}. Your relative lead changed {gold.ChangeLabel}. Purchases do not reduce cumulative earned gold." : "Comparable resource snapshots are unavailable. Events still show the observed sequence.";
        bool sparse = available && frames.Where(f => f.Seconds >= a!.Seconds && f.Seconds <= b!.Seconds).Zip(frames.Where(f => f.Seconds >= a!.Seconds && f.Seconds <= b!.Seconds).Skip(1), (x, y) => y.Seconds - x.Seconds).Any(gap => gap > 120);
        return new(contextStart, contextEnd, available ? a!.Seconds : null, available ? b!.Seconds : null, resources, economy, combat, objectives, vision, explanation, sparse);
    }
}
