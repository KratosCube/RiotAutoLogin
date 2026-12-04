using System;
using System.Collections.Generic;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed class ReviewPlayerFrame
{
    public int Id { get; set; }
    public int? Gold { get; set; }
    public int? Cs { get; set; }
    public int? Xp { get; set; }
    public int? Level { get; set; }
}

public sealed class ReviewFrame
{
    public int Seconds { get; set; }
    public int? BlueGold { get; set; }
    public int? RedGold { get; set; }
    public List<ReviewPlayerFrame> Players { get; set; } = new();
}

public sealed class ReviewEvent
{
    // Map data is nullable for older cached timelines; unknown is not zero.
    public int? TimestampMs { get; set; }
    public int? PositionX { get; set; }
    public int? PositionZ { get; set; }
    public int? BuildingTeam { get; set; }
    public string BuildingType { get; set; } = "";
    public string TowerType { get; set; } = "";
    public string LaneType { get; set; } = "";
    public int Seconds { get; set; }
    public string Kind { get; set; } = "";
    public int Actor { get; set; }
    public int Victim { get; set; }
    public int Team { get; set; }
    public int Item { get; set; }
    public int BeforeItem { get; set; }
    public int Skill { get; set; }
    public List<int> Assists { get; set; } = new();
    public string Detail { get; set; } = "";
    public bool Involves(int player) => Actor == player || Victim == player || Assists.Contains(player);
    public string Category => Kind switch
    {
        "CHAMPION_KILL" => "Combat",
        "ELITE_MONSTER_KILL" or "BUILDING_KILL" or "TURRET_PLATE_DESTROYED" => "Objectives",
        "ITEM_PURCHASED" or "ITEM_SOLD" or "ITEM_UNDO" or "ITEM_DESTROYED" => "Items",
        "WARD_PLACED" or "WARD_KILL" => "Vision",
        "SKILL_LEVEL_UP" => "Skills",
        _ => "Other"
    };
}

public sealed record ReviewStat(string Metric, string Value, string Opponent, string Difference);
public sealed record ReviewInsight(string Title, string Detail);
public sealed record PickRecommendation(string Champion, string Role, int Games, int Wins,
    double WinRate, double Lower, double Upper, int RecentGames, double RecentWinRate,
    int MatchupGames, double? MatchupWinRate, double Score, string Evidence, string Reason)
{
    public bool Supported => Games >= 5;
    public string Record => $"{Wins}W / {Games - Wins}L";
    public string Interval => $"{Lower:F0}–{Upper:F0}%";
    public string Form => $"{RecentWinRate:F0}% · {RecentGames} games";
    public string Matchup => MatchupGames > 0 ? $"{MatchupWinRate:F0}% · {MatchupGames} games" : "No matchup sample";
}

public static class MatchReview
{
    public static PerformancePlayer? RoleOpponent(PerformanceMatch match, PerformancePlayer player)
    {
        if (!new[] { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }.Contains(player.Role)) return null;
        var candidates = match.Players.Where(p => p.Team != player.Team && p.Role == player.Role).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    public static ReviewStat[] Stats(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent)
    {
        double minutes = match.Seconds / 60.0;
        ReviewStat Row(string name, double? value, double? other, string format = "N0", string suffix = "") => new(name,
            value.HasValue ? value.Value.ToString(format) + suffix : "—",
            other.HasValue ? other.Value.ToString(format) + suffix : "—",
            value.HasValue && other.HasValue ? (value.Value - other.Value).ToString("+0.##;-0.##;0") + suffix : "—");
        return new[]
        {
            Row("Champion damage / min", player.Damage / minutes, opponent?.Damage / minutes, "F0"),
            Row("CS / min", player.Cs / minutes, opponent?.Cs / minutes, "F2"),
            Row("Gold / min", player.Gold / minutes, opponent?.Gold / minutes, "F0"),
            Row("Vision / min", player.Vision / minutes, opponent?.Vision / minutes, "F2"),
            Row("Physical champion damage", player.PhysicalDamage, opponent?.PhysicalDamage),
            Row("Magic champion damage", player.MagicDamage, opponent?.MagicDamage),
            Row("True champion damage", player.TrueDamage, opponent?.TrueDamage),
            Row("Damage taken", player.DamageTaken, opponent?.DamageTaken),
            Row("Objective damage", player.ObjectiveDamage, opponent?.ObjectiveDamage),
            Row("Turret damage", player.TurretDamage, opponent?.TurretDamage),
            Row("Ally healing", player.Healing, opponent?.Healing),
            Row("Ally shielding", player.Shielding, opponent?.Shielding),
            Row("Wards placed", player.WardsPlaced, opponent?.WardsPlaced),
            Row("Wards cleared", player.WardsKilled, opponent?.WardsKilled),
            Row("Control wards bought", player.ControlWards, opponent?.ControlWards),
            Row("Time CCing others", player.CcSeconds, opponent?.CcSeconds, "N0", " s"),
            Row("Time dead", player.DeadSeconds, opponent?.DeadSeconds, "N0", " s")
        };
    }

    public static ReviewInsight[] Insights(PerformanceMatch match, IEnumerable<PerformanceMatch> history)
    {
        var peers = history.Where(g => g.Id != match.Id && g.Queue == match.Queue &&
            g.Own.Champion == match.Own.Champion && g.Own.Role == match.Own.Role && g.Seconds >= 300).ToArray();
        var result = new List<ReviewInsight>();
        var team = match.Players.Where(p => p.Team == match.Own.Team).ToArray();
        int damage = team.Sum(p => p.Damage), gold = team.Sum(p => p.Gold);
        result.Add(new("Your share of the team", $"{(damage > 0 ? (match.Own.Damage * 100.0 / damage).ToString("F1") + "% damage" : "Damage share unavailable")} · {(gold > 0 ? (match.Own.Gold * 100.0 / gold).ToString("F1") + "% gold" : "Gold share unavailable")}. Shares describe this game; they are not a performance grade."));
        if (match.Seconds < 300)
        {
            result.Add(new("Short game", "This game lasted less than five minutes. It is not compared with full-game baselines and does not influence pick recommendations."));
            return result.ToArray();
        }
        if (peers.Length < 5)
            result.Add(new("Build a personal baseline", $"{peers.Length} other imported games with {match.Own.Champion} in {match.Own.Role} / queue {match.Queue}. At least 5 are needed for a personal comparison. This match is excluded."));
        else
        {
            var baseline = PerformanceAnalysis.Totals(peers);
            result.Add(new("Farming compared with your history", $"{match.CsPerMinute:F1} CS/min here vs {baseline.Cs:F1} in {peers.Length} other {match.Own.Champion} / {match.Own.Role} games in this queue. Review the saved frames to see when your farming pace changed."));
            result.Add(new("Damage and vision compared with your history", $"{match.DamagePerMinute:F0} damage/min vs {baseline.Damage:F0}; {match.VisionPerMinute:F2} vision/min vs {baseline.Vision:F2}. Different game lengths and team compositions affect these values; they do not explain a win or loss by themselves."));
        }
        return result.ToArray();
    }

    public static (double Lower, double Upper) WinInterval(int wins, int games)
    {
        if (games <= 0) return (0, 100);
        const double z = 1.959963984540054;
        double p = wins / (double)games, z2 = z * z, divisor = 1 + z2 / games;
        double middle = (p + z2 / (2 * games)) / divisor;
        double radius = z * Math.Sqrt((p * (1 - p) + z2 / (4 * games)) / games) / divisor;
        return (Math.Max(0, middle - radius) * 100, Math.Min(1, middle + radius) * 100);
    }

    // A transparent ranking heuristic for one player's saved sample, not a
    // forecast, global meta statistic or claim that a champion causes wins.
    public static PickRecommendation[] Recommend(IEnumerable<PerformanceMatch> history, int queue, string role, string enemy = "")
    {
        if (!new[] { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }.Contains(role)) return Array.Empty<PickRecommendation>();
        var games = history.Where(g => g.Queue == queue && g.Own.Role == role && g.Seconds >= 300)
            .GroupBy(g => g.ReviewKey).Select(g => g.First()).ToArray();
        if (games.Length == 0) return Array.Empty<PickRecommendation>();
        double baseline = games.Count(g => g.Own.Win) / (double)games.Length;
        return games.GroupBy(g => g.Own.Champion).Select(group =>
        {
            var all = group.ToArray(); int wins = all.Count(g => g.Own.Win);
            var recent = all.OrderByDescending(g => g.Started).ThenBy(g => g.Id, StringComparer.Ordinal).Take(10).ToArray();
            var matchup = enemy.Length == 0 ? Array.Empty<PerformanceMatch>() : all.Where(g => RoleOpponent(g, g.Own)?.Champion == enemy).ToArray();
            double regularized = (wins + 10 * baseline) / (all.Length + 10);
            double form = (recent.Count(g => g.Own.Win) + 10 * baseline) / (recent.Length + 10);
            double versus = (matchup.Count(g => g.Own.Win) + 8 * regularized) / (matchup.Length + 8);
            double matchupWeight = .30 * matchup.Length / (matchup.Length + 8.0);
            double score = 100 * ((.85 - matchupWeight) * regularized + .15 * form + matchupWeight * versus);
            var interval = WinInterval(wins, all.Length);
            string evidence = all.Length < 5 ? "Exploratory · fewer than 5 games" : all.Length < 20 ? "Limited · 5–19 games" : "More history · 20+ games";
            string reason = $"{wins}/{all.Length} wins; recent {recent.Count(g => g.Own.Win)}/{recent.Length}. " +
                (enemy.Length == 0 ? "No opponent selected. " : matchup.Length == 0 ? $"No saved same-role games vs {enemy}; no matchup bonus. " : $"Vs {enemy}: {matchup.Count(g => g.Own.Win)}/{matchup.Length}; matchup weight {matchupWeight:P0}. ") +
                $"Ranking shrinks win rate toward your {baseline:P0} queue/role baseline with 10 prior games, then weights recent form 15%. Score is a heuristic, not your next-game win probability.";
            return new PickRecommendation(group.Key, role, all.Length, wins, wins * 100.0 / all.Length, interval.Lower, interval.Upper,
                recent.Length, recent.Count(g => g.Own.Win) * 100.0 / recent.Length, matchup.Length,
                matchup.Length == 0 ? null : matchup.Count(g => g.Own.Win) * 100.0 / matchup.Length, score, evidence, reason);
        }).OrderByDescending(r => r.Supported).ThenByDescending(r => r.Score).ThenByDescending(r => r.Games).ThenBy(r => r.Champion, StringComparer.Ordinal).ToArray();
    }
}
