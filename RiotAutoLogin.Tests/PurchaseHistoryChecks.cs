using RiotAutoLogin.Models;
internal static class PurchaseHistoryChecks
{
    internal static void Run()
    {
        var match = new PerformanceMatch { Seconds = 1800 };
        var timeline = new PerformanceTimeline { DetailVersion = 2, Plays = new()
        {
            new() { Seconds = 100, Kind = "ITEM_PURCHASED", Actor = 1, Item = 2003 },
            new() { Seconds = 100, Kind = "ITEM_PURCHASED", Actor = 1, Item = 2003 },
            new() { Seconds = 90, Kind = "ITEM_SOLD", Actor = 6, Item = 1056 },
            new() { Seconds = 101, Kind = "ITEM_UNDO", Actor = 1, BeforeItem = 3020, Item = 0 },
            new() { Seconds = 102, Kind = "ITEM_UNDO", Actor = 6, BeforeItem = 0, Item = 1056 },
            new() { Seconds = 103, Kind = "ITEM_DESTROYED", Actor = 1, Item = 1001 },
            new() { Seconds = 105, Kind = "ITEM_PURCHASED", Actor = 2, Item = 3071 },
            new() { Seconds = 106, Kind = "CHAMPION_KILL", Actor = 1, Victim = 6 },
            new() { Seconds = 1900, Kind = "ITEM_PURCHASED", Actor = 1, Item = 3020 }
        } };
        var events = PurchaseHistory.Select(match, 1, 6, timeline);
        if (events.Length != 6 || events[0].Seconds != 90 || events[1].Sequence != 0 || events[2].Sequence != 1) throw new Exception("Purchase chronology must retain stable same-second duplicates and only the selected pair.");
        if (events[3].IconId != 3020 || events[3].Item != 0 || events[4].IconId != 1056 || events[4].BeforeItem != 0) throw new Exception("Undo must preserve before/after direction without inventing inventory state.");
        if (events[5].Action != "Used / replaced") throw new Exception("Destroyed item events must not be labelled as purchases or sales.");
        if (PurchaseHistory.Select(match, 1, null, timeline).Any(e => e.PlayerId != 1) || PurchaseHistory.Select(match, 1, 6, null).Length != 0) throw new Exception("Missing comparison/timeline data must remain unavailable.");
        timeline.DetailVersion = 0; if (PurchaseHistory.Select(match, 1, 6, timeline).Length != 0) throw new Exception("Legacy text events must not produce invented purchase icons.");
        Console.WriteLine("Purchase history checks passed: selected-pair scope, stable duplicates, chronological order, undo direction, removal labels and missing/legacy guards.");
    }
}
