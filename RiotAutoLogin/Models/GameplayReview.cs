using System;
using System.Collections.Generic;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed record GameplayCard(string Title, string Value, string Detail);
public sealed record ReviewMoment(int Seconds, string Title, string Detail)
{
    public string Clock => $"{Seconds / 60:00}:{Seconds % 60:00}";
}
public sealed record GameplayPhase(string Phase, string Combat, string Vision, string Objectives);

// Descriptive evidence for the inspected participant; no inferred mechanics,
// global benchmarks, causal grades or invented values for absent snapshots.
public static class GameplayReview
{
    public static string RoleName(string role) => role switch
    {
        "TOP" => "Top", "JUNGLE" => "Jungle", "MIDDLE" => "Mid", "BOTTOM" => "Bot / ADC", "UTILITY" => "Support", _ => "Unassigned role"
    };
    public static bool HasLane(PerformanceMatch match) => (match.Map == 11 || match.Map == null && new[] { 400, 420, 440, 490, 710 }.Contains(match.Queue));
    public static string Focus(PerformanceMatch match, PerformancePlayer player) => !HasLane(match) ? "Team fights and survival" : player.Role switch
    {
        "UTILITY" => "Vision, team participation and survival",
        "JUNGLE" => "Resources, objective involvement and early fights",
        "TOP" => "Lane resources, XP and pressure",
        "BOTTOM" => "Farm, damage output and survival",
        "MIDDLE" => "Lane resources, XP and fight participation",
        _ => "Resources and team participation"
    };
    private static double? Participation(PerformanceMatch match, PerformancePlayer player)
    {
        int kills = match.Players.Where(p => p.Team == player.Team).Sum(p => p.Kills);
        return kills > 0 ? (player.Kills + player.Assists) * 100.0 / kills : null;
    }
    public static GameplayCard[] Cards(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline)
    {
        double minutes = Math.Max(1, match.Seconds) / 60.0;
        string Number(int? value) => value.HasValue ? value.Value.ToString("N0") : "—";
        string Rate(int value) => (value / minutes).ToString("F1");
        string Versus(Func<PerformancePlayer, int> value, string unit) => opponent == null ? "Choose an opponent to compare." : $"{opponent.Champion}: {Rate(value(opponent))} {unit}.";
        var participation = Participation(match, player);
        var combat = new GameplayCard("Fight participation", participation.HasValue ? $"{participation:F0}%" : "—", $"{player.Kills} kills + {player.Assists} assists · {player.Deaths} deaths. Share of your team's kills; not a performance grade.");
        var vision = new GameplayCard("Vision / min", (player.Vision / minutes).ToString("F2"), $"{Number(player.WardsPlaced)} wards placed · {Number(player.WardsKilled)} cleared · {Number(player.ControlWards)} control wards bought. {Versus(p => p.Vision, "vision/min")}");
        var farm = new GameplayCard("Farm / min", Rate(player.Cs), $"{player.Cs:N0} CS including jungle monsters. {Versus(p => p.Cs, "CS/min")}");
        var damage = new GameplayCard("Champion damage / min", Rate(player.Damage), $"{player.Damage:N0} total champion damage. {Versus(p => p.Damage, "damage/min")}");
        var survival = new GameplayCard("Deaths and downtime", $"{player.Deaths} deaths", $"Time dead: {Number(player.DeadSeconds)} s. Review the death timestamps below; the data does not explain why a death happened.");
        var lane = Checkpoint(match, player, opponent, timeline, 15);
        if (!HasLane(match)) return new[] { combat, damage, survival };
        if (player.Role == "UTILITY") return new[] { vision, combat, new GameplayCard("Ally protection", $"{Number(player.Healing)} heal · {Number(player.Shielding)} shield", "Totals on teammates. Champion kit and game length affect them; farming is not used as a support grade.") };
        if (player.Role == "JUNGLE")
        {
            var objectives = timeline?.DetailVersion >= 2 ? timeline.Plays.Where(p => p.Kind == "ELITE_MONSTER_KILL" && p.Team == player.Team).ToArray() : null;
            var involvement = objectives == null ? new GameplayCard("Epic monster involvement", "—", "Download match analysis to inspect recorded monster takedowns.") :
                new GameplayCard("Epic monster involvement", $"{objectives.Count(p => p.Actor == player.Id || p.Assists.Contains(player.Id))} / {objectives.Length}", "Recorded team epic monster takedowns with you as killer or listed assistant. This does not measure smite accuracy or all objective setup.");
            return new[] { involvement, farm, combat };
        }
        return player.Role == "BOTTOM" ? new[] { farm, damage, survival } : new[] { farm, lane, combat };
    }

    public static GameplayCard Checkpoint(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline, int minute)
    {
        string title = $"Lane at {minute} min";
        if (!HasLane(match)) return new(title, "Not applicable", "This match has no standard lane comparison.");
        if (opponent == null) return new(title, "—", "Choose an opponent to compare.");
        int? seconds = null, gold = null, cs = null, xp = null;
        if (timeline?.DetailVersion >= 2)
        {
            // Riot timestamps can drift; do not pretend a distant sample is @10/@15.
            var sample = timeline.Frames.Where(f => Math.Abs(f.Seconds - minute * 60) <= 15).OrderBy(f => Math.Abs(f.Seconds - minute * 60)).ThenBy(f => f.Seconds).FirstOrDefault();
            if (sample != null)
            {
                seconds = sample.Seconds;
                var a = sample.Players.FirstOrDefault(p => p.Id == player.Id); var b = sample.Players.FirstOrDefault(p => p.Id == opponent.Id);
                gold = Difference(a?.Gold, b?.Gold); cs = Difference(a?.Cs, b?.Cs); xp = Difference(a?.Xp, b?.Xp);
            }
        }
        else if (timeline != null && player.Id == match.OwnId && MatchReview.RoleOpponent(match, player)?.Id == opponent.Id)
        {
            var sample = timeline.Lane.FirstOrDefault(f => f.Minute == minute && Math.Abs(f.Seconds - minute * 60) <= 15);
            if (sample != null) { seconds = sample.Seconds; gold = sample.Gold; cs = sample.Cs; xp = sample.Xp; }
        }
        if (seconds == null) return new(title, "—", $"No saved sample within 15 s of {minute}:00. Download analysis if it is missing.");
        string Signed(int? value) => value.HasValue ? value.Value.ToString("+0;-0;0") : "—";
        return new(title, $"{Signed(gold)} gold · {Signed(cs)} CS", $"{Signed(xp)} XP · sampled {seconds / 60:00}:{seconds % 60:00} · {player.Champion} minus {opponent.Champion}." + (player.Role != opponent.Role ? " Manual comparison: different roles." : ""));
    }
    private static int? Difference(int? a, int? b) => a.HasValue && b.HasValue ? a.Value - b.Value : null;

    public static GameplayPhase[] Phases(PerformanceMatch match, PerformancePlayer player, PerformanceTimeline? timeline)
    {
        if (timeline?.DetailVersion < 2 || timeline == null) return Array.Empty<GameplayPhase>();
        return new[] { (0, 600, "0–10 min"), (600, 1200, "10–20 min"), (1200, int.MaxValue, "20+ min") }
            .Where(w => w.Item1 < match.Seconds).Select(w =>
            {
                var plays = timeline.Plays.Where(p => p.Seconds >= w.Item1 && p.Seconds < w.Item2 && p.Seconds <= match.Seconds).ToArray();
                var fights = plays.Where(p => p.Kind == "CHAMPION_KILL").ToArray();
                int kills = fights.Count(p => p.Actor == player.Id), deaths = fights.Count(p => p.Victim == player.Id), assists = fights.Count(p => p.Actor != player.Id && p.Victim != player.Id && p.Assists.Contains(player.Id));
                int teamObjectives = plays.Count(p => p.Kind is "ELITE_MONSTER_KILL" or "BUILDING_KILL" && p.Team == player.Team);
                int involved = plays.Count(p => p.Kind is "ELITE_MONSTER_KILL" or "BUILDING_KILL" && p.Team == player.Team && (p.Actor == player.Id || p.Assists.Contains(player.Id)));
                return new GameplayPhase(w.Item3, $"{kills} / {deaths} / {assists}", $"{plays.Count(p => p.Kind == "WARD_PLACED" && p.Actor == player.Id)} placed · {plays.Count(p => p.Kind == "WARD_KILL" && p.Actor == player.Id)} cleared", $"{involved} / {teamObjectives}");
            }).ToArray();
    }

    public static ReviewMoment[] Moments(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent, PerformanceTimeline? timeline)
    {
        if (timeline?.DetailVersion < 2 || timeline == null) return Array.Empty<ReviewMoment>();
        var result = new List<ReviewMoment>();
        var death = timeline.Plays.FirstOrDefault(p => p.Kind == "CHAMPION_KILL" && p.Victim == player.Id);
        if (death != null) result.Add(new(death.Seconds, "First death", "Inspect the farm and XP around this moment. The event alone cannot establish the cause."));
        var objective = timeline.Plays.FirstOrDefault(p => p.Kind == "ELITE_MONSTER_KILL" && p.Team == player.Team && (p.Actor == player.Id || p.Assists.Contains(player.Id)));
        if (objective != null) result.Add(new(objective.Seconds, "Epic monster takedown", objective.Detail.Trim().Replace('_', ' ') + " · you are listed as killer or assistant."));
        if (opponent != null)
        {
            var samples = timeline.Frames.Select(f => (f.Seconds, Lead: Difference(f.Players.FirstOrDefault(p => p.Id == player.Id)?.Gold, f.Players.FirstOrDefault(p => p.Id == opponent.Id)?.Gold))).ToArray();
            var swings = samples.Zip(samples.Skip(1), (a, b) => (a, b, Change: Difference(b.Lead, a.Lead)))
                .Where(s => s.Change.HasValue && s.b.Seconds > s.a.Seconds).OrderBy(s => s.Change).ToArray();
            if (swings.FirstOrDefault() is var swing && swing.Change < 0)
                result.Add(new(swing.b.Seconds, "Largest observed gold setback", $"{swing.Change:+0;-0;0} gold in your lead over {opponent.Champion}, between {swing.a.Seconds / 60:00}:{swing.a.Seconds % 60:00} and {swing.b.Seconds / 60:00}:{swing.b.Seconds % 60:00}. Compare the events in that interval."));
        }
        return result.OrderBy(p => p.Seconds).Take(3).ToArray();
    }
}
