using RiotAutoLogin.Models;

internal static class ContextAnalysisChecks
{
    private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static void Run()
    {
        var player = new PerformancePlayer { Id = 1, Team = 100, Role = "TOP", Champion = "Camille" };
        var enemy = new PerformancePlayer { Id = 6, Team = 200, Role = "TOP", Champion = "Darius" };
        var match = new PerformanceMatch { Id = "context", OwnId = 1, Seconds = 1800, Queue = 420, Map = 11, Players = new() { player, enemy } };
        var timeline = new PerformanceTimeline { DetailVersion = 2 };
        for (int minute = 0; minute <= 30; minute++)
        {
            timeline.Frames.Add(new() { Seconds = minute == 10 ? 601 : minute * 60, BlueGold = 5000 + minute * 1700 + (minute >= 18 ? 600 : 0), RedGold = 5000 + minute * 1650 + (minute >= 10 ? 3000 : 0),
                Players = new()
                {
                    new() { Id = 1, Gold = 1000 + minute * 350 + (minute >= 18 ? 600 : 0), Cs = minute <= 12 ? minute * 7 : minute <= 14 ? 84 : 84 + (minute - 14) * 7, Xp = minute * 420, Level = Math.Min(18, 1 + minute / 2) },
                    new() { Id = 6, Gold = 1000 + minute * 330 + (minute >= 10 ? 900 : 0), Cs = minute * 7, Xp = minute * 430, Level = Math.Min(18, 1 + minute / 2 + (minute >= 6 ? 2 : 0)) }
                } });
        }
        var purchase = new ReviewEvent { Seconds = 610, Kind = "ITEM_PURCHASED", Actor = 1, Team = 100, Item = 2003 };
        timeline.Plays.AddRange(new[] {
            new ReviewEvent { Seconds = 590, Kind = "CHAMPION_KILL", Actor = 6, Victim = 1, Team = 200 },
            new ReviewEvent { Seconds = 640, Kind = "ELITE_MONSTER_KILL", Actor = 7, Team = 200, Detail = "DRAGON" },
            purchase, purchase,
            new ReviewEvent { Seconds = 620, Kind = "WARD_PLACED", Actor = 1, Team = 100 },
            new ReviewEvent { Seconds = 650, Kind = "CHAMPION_KILL", Actor = 3, Victim = 8, Team = 100 },
            new ReviewEvent { Seconds = 1030, Kind = "CHAMPION_KILL", Actor = 1, Victim = 6, Team = 100 },
            new ReviewEvent { Seconds = 1090, Kind = "BUILDING_KILL", Actor = 2, Team = 100, Detail = "TOP tower" },
            new ReviewEvent { Seconds = 1801, Kind = "CHAMPION_KILL", Actor = 1, Victim = 6, Team = 100 }
        });
        var moments = ContextAnalysis.Moments(match, player, enemy, timeline);
        var setback = moments.Single(m => m.Kind == "Gold setback");
        Check(setback.StartSeconds == 540 && setback.EndSeconds == 601 && setback.Detail.Contains("-880") && setback.Detail.Contains("lead lost"), "Gold setbacks must compare both gains over the exact observed interval and disclose a lead reversal.");
        var gain = moments.Single(m => m.Kind == "Gold gain");
        Check(gain.Seconds == 1080 && gain.Detail.Contains("620") && gain.Detail.Contains("lead recovered"), "Positive swings must be surfaced, not just negative moments.");
        Check(moments.Any(m => m.Kind == "Team swing" && m.Detail.Contains("-2950")), "Team swings must be separate from the player's lane swing.");
        Check(moments.Any(m => m.Kind == "Level gap" && m.Title == "Level 6 gap") && moments.Any(m => m.Kind == "Farm divergence"), "Level milestones and comparable farming windows must be backed by saved samples.");
        Check(moments.Any(m => m.Kind == "Death then objective" && m.StartSeconds == 590 && m.EndSeconds == 640) && moments.Any(m => m.Kind == "Fight then objective"), "Combat-to-objective sequences must be ordered within the bounded time horizon.");
        var context = ContextAnalysis.Describe(match, player, enemy, timeline, setback);
        var gold = context.Resources.Single(r => r.Metric == "Gold earned");
        Check(gold.PlayerGain == 350 && gold.OpponentGain == 1230 && gold.Before == 180 && gold.After == -700 && gold.Change == -880, "Before/after evidence must explain losing relative gold despite gaining actual gold.");
        Check(context.Start == 480 && context.End == 661 && context.SampleStart == 540 && context.SampleEnd == 601 && !context.Sparse, "Surrounding events and measured samples must retain distinct, exact bounds.");
        var events = ContextAnalysis.Events(match, player, enemy, timeline, context.Start, context.End);
        Check(events.Select(e => e.Seconds).SequenceEqual(events.Select(e => e.Seconds).OrderBy(x => x)) && events.Count(e => e.Kind == "ITEM_PURCHASED") == 2, "Same-second purchases may be legitimate: preserve all records and chronological ordering.");
        Check(events.Any(e => e.Actor == 3) && !ContextAnalysis.Events(match, player, enemy, timeline, 480, 661, 1).Any(e => e.Actor == 3), "Key context includes team fights; the pair-only filter must exclude other players.");
        Check(ContextAnalysis.Events(match, player, enemy, timeline, 480, 661, 2, "Items").Length == 2, "Category and scope filters must compose without dropping repeated records.");
        var reversed = ContextAnalysis.Describe(match, enemy, player, timeline, setback);
        Check(reversed.Resources[0].Change == 880 && reversed.Economy.Contains("2950"), "Inspecting the red side must reverse both lane and team signs.");
        timeline.Frames[10].Players[1].Xp = null;
        Check(ContextAnalysis.Describe(match, player, enemy, timeline, setback).Resources.Single(r => r.Metric == "XP").Change == null, "Missing XP must not become a zero or an inferred delta.");
        var distant = new ReviewMoment(400, "Gap", "") { StartSeconds = 400, EndSeconds = 450 };
        var sparse = new PerformanceTimeline { DetailVersion = 2, Frames = new() { timeline.Frames[0], timeline.Frames[10] } };
        Check(ContextAnalysis.Describe(match, player, enemy, sparse, distant).Resources.All(r => r.Change == null), "Distant samples cannot fabricate an interval's resource evidence.");
        player.Role = enemy.Role = "UTILITY";
        Check(ContextAnalysis.Moments(match, player, enemy, timeline).All(m => m.Kind != "Farm divergence"), "Supports must not receive farming-divergence highlights.");
        player.Role = enemy.Role = "TOP"; match.Map = 12; match.Queue = 450;
        Check(ContextAnalysis.Moments(match, player, enemy, timeline).All(m => m.Kind != "Farm divergence"), "Non-lane modes cannot receive lane farming advice.");
        Check(ContextAnalysis.Moments(match, player, enemy, new()).Length == 0 && ContextAnalysis.Events(match, player, null, null, 0, 100).Length == 0, "Legacy and absent timelines cannot synthesize context events or automatic moments.");
        var noEnemy = ContextAnalysis.Describe(match, player, null, timeline, setback);
        Check(noEnemy.Resources[0].PlayerGain == 350 && noEnemy.Resources[0].Change == null, "An absent opponent must retain own gains while withholding relative comparisons.");
        // Scrambled source order must not change any observation.
        timeline.Frames.Reverse(); timeline.Plays.Reverse(); match.Map = 11; match.Queue = 420;
        Check(ContextAnalysis.Moments(match, player, enemy, timeline).Single(m => m.Kind == "Gold setback").EndSeconds == 601, "Analysis must order actual timestamps rather than rely on collection order.");
        Console.WriteLine("Context analysis checks passed: measured gain/lead decomposition, positive/negative/team swings, level and farming evidence, role guards, combat-objective sequences, same-second records, unknown data, scopes and timestamp ordering.");
    }
}
