using RiotAutoLogin.Models;

internal static class VisionReviewChecks
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    internal static void Run()
    {
        var player = new PerformancePlayer { Id = 5, Team = 100, Role = "UTILITY" };
        var opponent = new PerformancePlayer { Id = 10, Team = 200, Role = "UTILITY" };
        var match = new PerformanceMatch { Seconds = 650, Players = new() { player, opponent } };
        var timeline = new PerformanceTimeline { DetailVersion = 2, Plays = new()
        {
            new() { Seconds = -1, Kind = "WARD_PLACED", Actor = 5 },
            new() { Seconds = 0, Kind = "WARD_PLACED", Actor = 5 },
            new() { Seconds = 299, Kind = "WARD_KILL", Actor = 5 },
            new() { Seconds = 300, Kind = "WARD_PLACED", Actor = 5 },
            new() { Seconds = 500, Kind = "WARD_KILL", Actor = 10 },
            new() { Seconds = 509, Kind = "WARD_PLACED", Actor = 5 },
            new() { Seconds = 510, Kind = "WARD_PLACED", Actor = 5 },
            new() { Seconds = 599, Kind = "WARD_KILL", Actor = 5 },
            new() { Seconds = 600, Kind = "ELITE_MONSTER_KILL", Team = 200, Detail = "DRAGON INFERNAL" },
            new() { Seconds = 600, Kind = "WARD_PLACED", Actor = 5 },
            new() { Seconds = 649, Kind = "WARD_PLACED", Actor = 1 },
            new() { Seconds = 650, Kind = "WARD_PLACED", Actor = 10 },
            new() { Seconds = 651, Kind = "WARD_PLACED", Actor = 5 }
        } };
        var bins = VisionReview.Buckets(match, player, opponent, timeline);
        Check(bins.Length == 3 && bins[^1].Label == "10:00–10:50", "A short final interval must retain its actual duration.");
        Check(bins[0].Placed == 1 && bins[0].Cleared == 1 && bins[1].Placed == 3 && bins[2].Placed == 1,
            "Every valid event must count exactly once, including exact bin boundaries, excluding other players and out-of-game events.");
        Check(bins[^1].OpponentPlaced == 1 && bins[0].OpponentPlaced == 0, "Known zero and a final-instant event must be preserved.");
        Check(VisionReview.Buckets(match, player, null, timeline).All(b => b.OpponentPlaced == null && b.OpponentCleared == null), "An unselected opponent is unknown, never a zero-event opponent.");
        var objective = VisionReview.Objectives(match, player, opponent, timeline).Single();
        Check(objective.WindowStart == 510 && objective.Placed == 1 && objective.Cleared == 1 && objective.OpponentCleared == 0 && objective.Team == 200,
            "Objective context must include the exact prior 90 seconds, exclude simultaneous/future events, and preserve the takedown team.");
        match.Seconds = 300;
        Check(VisionReview.Buckets(match, player, opponent, timeline).Single().Placed == 2, "A game ending exactly at a bin boundary must keep its final event without an empty extra bin.");
        Check(VisionReview.Buckets(match, player, opponent, new()).Length == 0 && VisionReview.Objectives(match, player, opponent, null).Length == 0,
            "Missing or legacy timelines must not claim zero activity or objective coverage.");
        Console.WriteLine("Vision evidence checks passed: interval boundaries, player attribution, missing opponents, partial games and pre-objective timing.");
    }
}
