using RiotAutoLogin.Models;

internal static class GameplayReviewChecks
{
    private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static void Run()
    {
        var own = new PerformancePlayer { Id = 1, Team = 100, Champion = "Gnar", Role = "TOP", Kills = 2, Deaths = 2, Assists = 3, Cs = 150, Damage = 20000, Vision = 12 };
        var enemy = new PerformancePlayer { Id = 6, Team = 200, Champion = "Renekton", Role = "TOP", Cs = 180, Damage = 22000, Vision = 10 };
        var support = new PerformancePlayer { Id = 5, Team = 100, Champion = "Lulu", Role = "UTILITY", Cs = 25, Vision = 60, Healing = null, Shielding = 4000, WardsPlaced = 20, WardsKilled = 8, ControlWards = 5 };
        var match = new PerformanceMatch { Id = "review", OwnId = 1, Queue = 420, Map = 11, Seconds = 1800, Players = new() { own, enemy, support } };
        var timeline = new PerformanceTimeline { DetailVersion = 2, Frames = new()
        {
            new() { Seconds = 595, Players = new() { new() { Id = 1, Gold = 3000, Cs = 70, Xp = 4000, Level = 7 }, new() { Id = 6, Gold = 3400, Cs = 80, Xp = 4200, Level = 8 } } },
            new() { Seconds = 610, Players = new() { new() { Id = 1, Gold = 3200, Cs = 72, Xp = 4100, Level = 7 }, new() { Id = 6, Gold = 3700, Cs = 82, Xp = 4300, Level = 8 } } },
            new() { Seconds = 940, Players = new() { new() { Id = 1, Gold = 4000, Cs = 90, Xp = null }, new() { Id = 6, Gold = 4500, Cs = 95, Xp = 6000 } } }
        }, Plays = new()
        {
            new() { Seconds = 599, Kind = "CHAMPION_KILL", Actor = 6, Victim = 1, Team = 200 },
            new() { Seconds = 600, Kind = "CHAMPION_KILL", Actor = 1, Victim = 6, Team = 100 },
            new() { Seconds = 700, Kind = "CHAMPION_KILL", Actor = 5, Victim = 6, Team = 100, Assists = new() { 1, 1 } },
            new() { Seconds = 800, Kind = "ELITE_MONSTER_KILL", Actor = 5, Team = 100, Assists = new() { 1 } },
            new() { Seconds = 801, Kind = "ELITE_MONSTER_KILL", Actor = 6, Team = 200 },
            new() { Seconds = 1000, Kind = "WARD_PLACED", Actor = 1 },
            new() { Seconds = 1100, Kind = "WARD_KILL", Actor = 5 }
        } };
        var top = GameplayReview.Cards(match, own, enemy, timeline);
        var utility = GameplayReview.Cards(match, support, enemy, timeline);
        Check(top[0].Title == "Farm / min" && utility[0].Title == "Vision / min" && utility.All(c => c.Title != "Farm / min"), "Support review must prioritize vision/protection instead of a farming grade.");
        Check(utility.Last().Value == $"— heal · {4000:N0} shield", "Missing ally healing must remain unknown while known shielding is preserved.");
        var at10 = GameplayReview.Checkpoint(match, own, enemy, timeline, 10);
        Check(at10.Value.Contains("-400") && at10.Detail.Contains("09:55"), "Checkpoints must choose the nearest actual timestamp, including one just before the target.");
        var at15 = GameplayReview.Checkpoint(match, own, enemy, timeline, 15);
        Check(at15.Value == "—", "A distant 15:40 sample cannot be silently labelled 15:00.");
        var phases = GameplayReview.Phases(match, own, timeline);
        Check(phases[0].Combat == "0 / 1 / 0" && phases[1].Combat == "1 / 0 / 1", "Phase boundaries must count each selected-player kill/death/assist in exactly one interval.");
        Check(phases[1].Objectives == "1 / 1" && GameplayReview.Phases(match, enemy, timeline)[1].Objectives == "1 / 1", "Objective involvement must use the selected player's team and only explicit listed involvement.");
        var moments = GameplayReview.Moments(match, own, enemy, timeline);
        Check(moments.Any(m => m.Title == "First death" && m.Seconds == 599) && moments.Any(m => m.Title.Contains("gold") && m.Seconds == 610), "Review links must point to the actual death and observed gold change.");
        Check(GameplayReview.Moments(match, support, enemy, timeline).All(m => m.Title != "First death"), "Another player's review cannot reuse the account owner's death.");
        Check(GameplayReview.Phases(match, own, new()).Length == 0 && GameplayReview.Moments(match, own, enemy, null).Length == 0, "Legacy/missing timelines must not invent event summaries or moments.");
        own.Role = "JUNGLE";
        Check(GameplayReview.Cards(match, own, enemy, timeline)[0].Value == "1 / 1", "Jungle focus must count observed epic monster involvement without borrowing enemy objectives.");
        match.Queue = 450; match.Map = 12;
        Check(GameplayReview.Checkpoint(match, own, enemy, timeline, 10).Value == "Not applicable" && GameplayReview.Cards(match, own, enemy, timeline)[0].Title == "Fight participation", "ARAM must not receive lane/jungle coaching.");
        Console.WriteLine("Gameplay review checks passed: role priorities, selected-player context, missing data, irregular timestamps, phase boundaries, objective evidence and linked review moments.");
    }
}
