using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RiotAutoLogin.Models;

public sealed class PerformancePlayer
{
    public int Id { get; set; }
    public int Team { get; set; }
    public string Puuid { get; set; } = "";
    public string Name { get; set; } = "";
    public string Champion { get; set; } = "";
    public string Role { get; set; } = "";
    public bool Win { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int Assists { get; set; }
    public int Cs { get; set; }
    public int Damage { get; set; }
    public int Gold { get; set; }
    public int Vision { get; set; }
    // Nullable additions keep legacy saved games honest: missing data is not zero.
    public int? PhysicalDamage { get; set; }
    public int? MagicDamage { get; set; }
    public int? TrueDamage { get; set; }
    public int? DamageTaken { get; set; }
    public int? ObjectiveDamage { get; set; }
    public int? TurretDamage { get; set; }
    public int? Healing { get; set; }
    public int? Shielding { get; set; }
    public int? WardsPlaced { get; set; }
    public int? WardsKilled { get; set; }
    public int? ControlWards { get; set; }
    public int? CcSeconds { get; set; }
    public int? DeadSeconds { get; set; }
    public int? Level { get; set; }
    public int? Spell1 { get; set; }
    public int? Spell2 { get; set; }
    public List<int> Items { get; set; } = new();
    public List<int> Runes { get; set; } = new();
    [JsonIgnore] public string KdaLabel => $"{Kills} / {Deaths} / {Assists}";
    [JsonIgnore] public string BuildLabel => Items.Count > 0 ? string.Join(" · ", Items) : "No items";
    [JsonIgnore] public string RunesLabel => Runes.Count > 0 ? string.Join(" · ", Runes) : "Unavailable";
}

public sealed class PerformanceMatch
{
    public int DetailVersion { get; set; }
    public string Id { get; set; } = "";
    public long Started { get; set; }
    public int Seconds { get; set; }
    public int Queue { get; set; }
    public string Patch { get; set; } = "";
    public int? Map { get; set; }
    public string Mode { get; set; } = "";
    public int OwnId { get; set; }
    public List<PerformancePlayer> Players { get; set; } = new();
    public List<string> Objectives { get; set; } = new();
    [JsonIgnore] public string SourceIdentity { get; set; } = "";
    [JsonIgnore] public string SourceLabel { get; set; } = "";
    [JsonIgnore] public string ReviewKey => Id + "/" + OwnId;
    [JsonIgnore] public PerformancePlayer Own => Players.Single(p => p.Id == OwnId);
    [JsonIgnore] public double CsPerMinute => Own.Cs * 60.0 / Seconds;
    [JsonIgnore] public double DamagePerMinute => Own.Damage * 60.0 / Seconds;
    [JsonIgnore] public double VisionPerMinute => Own.Vision * 60.0 / Seconds;
    [JsonIgnore] public double? KillParticipation => Players.Where(p => p.Team == Own.Team).Sum(p => p.Kills) is var kills && kills > 0
        ? (Own.Kills + Own.Assists) * 100.0 / kills : null;
    [JsonIgnore] public string PlayedLabel => DateTimeOffset.FromUnixTimeSeconds(Started).LocalDateTime.ToString("dd MMM · HH:mm");
    [JsonIgnore] public string DurationLabel => $"{Seconds / 60}:{Seconds % 60:00}";
    [JsonIgnore] public string QueueLabel => Queue switch { 420 => "Solo / Duo", 440 => "Flex", 450 => "ARAM", 400 => "Normal Draft", 490 => "Quickplay", 710 => "Ranked 5s", _ => Mode.Length > 0 ? Mode.Replace('_', ' ') : "Other · " + Queue };
    [JsonIgnore] public string ResultLabel => Own.Win ? "WIN" : "LOSS";
    [JsonIgnore] public string LibraryLabel => $"{DateTimeOffset.FromUnixTimeSeconds(Started).LocalDateTime:MMM d · HH:mm} · {Seconds / 60}:{Seconds % 60:00}";
    [JsonIgnore] public string Label => $"{DateTimeOffset.FromUnixTimeSeconds(Started).LocalDateTime:g}   {(Own.Win ? "WIN" : "LOSS")}   {Own.Champion} · {Own.Role}   {Own.KdaLabel}   {CsPerMinute:F1} CS/min";
}

public sealed class LaneFrame
{
    public int Minute { get; set; }
    public int Seconds { get; set; }
    public int Gold { get; set; }
    public int Cs { get; set; }
    public int Xp { get; set; }
}

public sealed class PerformanceTimeline
{
    public int MapDetailVersion { get; set; }
    public int DetailVersion { get; set; }
    public List<LaneFrame> Lane { get; set; } = new();
    public List<string> Events { get; set; } = new();
    public List<ReviewFrame> Frames { get; set; } = new();
    public List<ReviewEvent> Plays { get; set; } = new();
    public string Status { get; set; } = "";
    public string Checkpoint(int minute)
    {
        var f = Lane.SingleOrDefault(f => f.Minute == minute);
        return f == null ? $"@{minute}: unavailable" : $"@{minute} (frame {f.Seconds / 60:00}:{f.Seconds % 60:00}): {f.Gold:+#;-#;0} gold · {f.Cs:+#;-#;0} CS · {f.Xp:+#;-#;0} XP";
    }
}

public sealed class PerformanceHistory
{
    public string Puuid { get; set; } = "";
    public int OlderOffset { get; set; }
    public long ArchiveUntil { get; set; }
    public bool EndReached { get; set; }
    public DateTimeOffset? Synced { get; set; }
    public Dictionary<string, PerformanceMatch> Games { get; set; } = new();
    public Dictionary<string, PerformanceTimeline> Timelines { get; set; } = new();
}

public sealed record PerformanceFilter(int Queue = 0, string Role = "", string Champion = "", string Patch = "", int Days = 30);
public sealed record PerformanceTotals(int Games, double WinRate, double Kda, double Cs, double Damage, double? Kp, double Vision);
public sealed record ChampionPerformance(string Champion, string Role, int Games, double WinRate, double Kda, double Cs, double Damage);

public static class PerformanceAnalysis
{
    public static PerformanceMatch[] Select(IEnumerable<PerformanceMatch> games, PerformanceFilter filter, DateTimeOffset now, bool previous = false)
    {
        long end = now.AddDays(previous ? -filter.Days : 0).ToUnixTimeSeconds();
        long start = now.AddDays(previous ? -2 * filter.Days : -filter.Days).ToUnixTimeSeconds();
        return games.Where(g => g.Started >= start && (previous ? g.Started < end : g.Started <= end) &&
            (filter.Queue == 0 || g.Queue == filter.Queue) && (filter.Role == "" || g.Own.Role == filter.Role) &&
            (filter.Champion == "" || g.Own.Champion == filter.Champion) && (filter.Patch == "" || g.Patch == filter.Patch))
            .OrderBy(g => g.Started).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
    }
    public static PerformanceTotals Totals(IReadOnlyCollection<PerformanceMatch> games)
    {
        if (games.Count == 0) return new(0, 0, 0, 0, 0, null, 0);
        long seconds = 0, kills = 0, assists = 0, deaths = 0, cs = 0, damage = 0, vision = 0;
        int wins = 0, kpCount = 0; double kpTotal = 0;
        foreach (var game in games)
        {
            var own = game.Own;
            seconds += game.Seconds; kills += own.Kills; assists += own.Assists; deaths += own.Deaths;
            cs += own.Cs; damage += own.Damage; vision += own.Vision; if (own.Win) wins++;
            int teamKills = 0; foreach (var player in game.Players) if (player.Team == own.Team) teamKills += player.Kills;
            if (teamKills > 0) { kpTotal += (own.Kills + own.Assists) * 100.0 / teamKills; kpCount++; }
        }
        double minutes = seconds / 60.0;
        return new(games.Count, wins * 100.0 / games.Count, (kills + assists) / (double)Math.Max(1L, deaths),
            cs / minutes, damage / minutes, kpCount == 0 ? null : kpTotal / kpCount, vision / minutes);
    }

    public static ChampionPerformance[] Champions(IEnumerable<PerformanceMatch> games) => games.GroupBy(g => (g.Own.Champion, g.Own.Role))
        .Select(group => { var t = Totals(group.ToArray()); return new ChampionPerformance(group.Key.Champion, group.Key.Role, t.Games, t.WinRate, t.Kda, t.Cs, t.Damage); })
        .OrderByDescending(c => c.Games).ThenBy(c => c.Champion).ToArray();
    public static double[] Rolling(IReadOnlyList<double> values, int window = 5)
    {
        var result = new double[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            double sum = 0; int known = 0;
            if (window > 0) for (int j = Math.Max(0, i - window + 1); j <= i; j++)
                if (double.IsFinite(values[j])) { sum += values[j]; known++; }
            result[i] = known == 0 ? double.NaN : sum / known;
        }
        return result;
    }
}
