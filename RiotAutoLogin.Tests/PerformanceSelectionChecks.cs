using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.Text.Json;

internal static class PerformanceSelectionChecks
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static PerformanceMatch Match(string id, int own, int detail = 2) => new() { Id = id, OwnId = own, DetailVersion = detail, Seconds = 1200, Queue = 420, Started = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Players = new()
    { new() { Id = 1, Puuid = "one", Champion = "Ashe", Role = "BOTTOM", Team = 100, Win = true, Cs = 100, Damage = 10000, Kills = 4, Assists = 3, Deaths = 2 },
      new() { Id = 6, Puuid = "two", Champion = "Jinx", Role = "BOTTOM", Team = 200, Win = false, Cs = 200, Damage = 20000, Kills = 2, Assists = 1, Deaths = 4 } } };
    internal static async Task Run(string root)
    {
        var first = new PerformanceHistory { Puuid = "one" }; first.Games["EUW1_same"] = Match("EUW1_same", 1); first.Games["EUW1_only"] = Match("EUW1_only", 1);
        var second = new PerformanceHistory { Puuid = "two" }; second.Games["EUW1_same"] = Match("EUW1_same", 6);
        var alias = new PerformanceHistory { Puuid = "one" }; alias.Games["EUW1_same"] = Match("EUW1_same", 1, 0);
        var legacy = new PerformanceTimeline { DetailVersion = 0, Lane = new() { new() { Gold = 300 } } };
        first.Timelines["EUW1_only"] = legacy;
        first.Timelines["EUW1_same"] = new() { DetailVersion = 2, Frames = new() { new() { Seconds = 60, Players = new() { new() { Id = 1, Xp = 100 }, new() { Id = 6, Xp = 200 } } } } };
        var inputs = new[] { new PerformanceAccountHistory("first", "Main#TAG", first), new PerformanceAccountHistory("second", "Alt#TAG", second), new PerformanceAccountHistory("alias", "Old name", alias) };
        string before = JsonSerializer.Serialize(inputs);
        var view = PerformanceSelection.Build(inputs);
        Check(view.Games.Length == 3 && view.UniqueMatches == 2, "Same-player duplicates must collapse while two selected players in one match remain separate observations.");
        Check(view.Games.Single(g => g.ReviewKey == "EUW1_same/6").SourceIdentity == "second" && view.Games.Single(g => g.ReviewKey == "EUW1_same/1").SourceIdentity == "first", "Each observation must retain the correct owning account and the best saved detail.");
        Check(view.Timelines["EUW1_same/6"].Frames[0].Players.Single(p => p.Id == 6).Xp == 200 && ReferenceEquals(view.Timelines["EUW1_only/1"], legacy), "Full shared timelines can be reused; legacy lane-only data must remain attached to its owning perspective.");
        var carried = PerformanceSelection.Build(new[] { inputs[1] }, first.Timelines);
        Check(carried.Timelines.ContainsKey("EUW1_same/6") && !carried.Timelines.ContainsKey("EUW1_only/6"), "Known complete timelines must remain usable after the other account is deselected, without inventing account observations.");
        var laneOnly = PerformanceSelection.Build(new[] { inputs[1] }, new Dictionary<string, PerformanceTimeline> { ["EUW1_same"] = legacy });
        Check(laneOnly.Timelines.Count == 0, "A legacy lane-only timeline must never be reused for another account perspective.");
        var totals = PerformanceAnalysis.Totals(view.Games);
        Check(totals.Games == 3 && Math.Abs(totals.WinRate - 200.0/3) < .001 && Math.Abs(totals.Cs - 400.0/60) < .001, "Combined statistics must use player observations and duration weighting rather than averaging account percentages.");
        Check(MatchReview.Recommend(view.Games, 420, "BOTTOM").Sum(p => p.Games) == 3, "Pick evidence must include both selected participants instead of deduplicating only by match ID.");
        Check(JsonSerializer.Serialize(inputs) == before && view.Games.All(g => !ReferenceEquals(g, first.Games.GetValueOrDefault(g.Id))), "Building combined views must not mutate or replace persistent account histories.");
        Check(PerformanceSelection.Build(Array.Empty<PerformanceAccountHistory>()).Games.Length == 0, "An empty checkbox selection must show an empty sample.");
        first.EndReached = true;
        Check(PerformanceSelection.Plan(inputs, true).All(p => p.Identity != "first"), "Older imports must skip accounts that already reached the end.");
        foreach (int count in new[] { 1, 2, 3, 10, 25 })
        {
            var many = Enumerable.Range(0, count).Select(i => new PerformanceAccountHistory("account-" + i, "Account " + i, new())).ToArray();
            var plan = PerformanceSelection.Plan(many, false);
            Check(plan.Sum(p => p.Count) == 20 && plan.All(p => p.Count is >= 1 and <= 20), "Every combined import click must cap requested game entries at 20 total.");
            Check(PerformanceSelection.Plan(many, false, 1)[0].Identity == many[1 % count].Identity, "Batch order must rotate rather than always favoring the first account.");
        }
        var settings = new PerformanceStore(Path.Combine(root, "selection-settings")); settings.SaveSelection(new[] { "first", "second", "first" });
        Check(settings.LoadSelection()!.SequenceEqual(new[] { "first", "second" }), "The explicit account checkbox selection must survive reopening without duplicates.");
        settings.SaveSelection(Array.Empty<string>()); Check(settings.LoadSelection()!.Length == 0, "An explicit empty selection must not silently reselect the first account.");
        File.WriteAllText(Path.Combine(root, "selection-settings", "selected-accounts.json"), "broken"); Check(settings.LoadSelection() == null, "Damaged selection preferences must not damage match histories.");
        await CheckBatchLimits(root);
        Console.WriteLine("Multiple-account analysis checks passed: observation identity, shared/legacy timelines, weighted totals, pick evidence, immutable source histories, empty/remembered selection and fair bounded imports.");
    }
    private static async Task CheckBatchLimits(string root)
    {
        int requested = 0, details = 0, active = 0, maximumActive = 0;
        var store = new PerformanceStore(Path.Combine(root, "selection-imports"));
        Task<JsonElement?> Get(string url, string key, CancellationToken token)
        {
            active++; maximumActive = Math.Max(maximumActive, active);
            try
            {
                var uri = new Uri(url);
                if (url.Contains("/ids?"))
                {
                    int count = int.Parse(uri.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("count=")).Split('=')[1]); requested += count;
                    string puuid = uri.AbsolutePath.Split('/')[6];
                    return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(Enumerable.Range(0,count).Select(i => "EUW1_" + puuid + "_" + i).ToArray()));
                }
                details++; string id = uri.Segments.Last();
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { metadata = new { matchId = id }, info = new { gameCreation = 1000000L, gameDuration = 600, queueId = 420, gameVersion = "16.23.1", participants = new[] { new { participantId = 1, puuid = "self", championName = "Ashe", teamPosition = "BOTTOM", teamId = 100 } } } }));
            }
            finally { active--; }
        }
        var service = new PerformanceService(Get, store);
        var accounts = Enumerable.Range(0,10).Select(i => new Account { GameName = "Account" + i, TagLine = "TAG", Region = "euw1" }).ToArray();
        var histories = accounts.ToDictionary(AnnualCsStore.Identity, _ => new PerformanceHistory { Puuid = "self" });
        foreach (var page in PerformanceSelection.Plan(histories.Select(p => new PerformanceAccountHistory(p.Key,p.Key,p.Value)), false))
            await service.SyncAsync(accounts.Single(a => AnnualCsStore.Identity(a) == page.Identity), histories[page.Identity], "fixture", false, null, default, page.Count);
        Check(requested == 20 && details == 20 && maximumActive == 1 && histories.Values.All(h => h.Games.Count == 2 && !h.EndReached && h.OlderOffset == 2), "Ten selected accounts must import sequentially with two entries each, correct cursors and no false end-of-history flags.");
        foreach (var account in accounts) Check(store.Load(AnnualCsStore.Identity(account)).Games.Count == 2, "Each account checkpoint must remain in its own file.");
        var fresh = new PerformanceHistory { Puuid = "self" };
        await service.SyncAsync(new Account { GameName = "Fresh", TagLine = "TAG", Region = "euw1" }, fresh, "fixture", true, null, default, 2);
        Check(fresh.ArchiveUntil > 0 && fresh.Games.Count == 2 && !fresh.EndReached, "An older-game batch that includes a newly selected account must initialize a real archive anchor instead of requesting history before Unix epoch zero.");
        using var canceled = new CancellationTokenSource(); canceled.Cancel(); int before = details;
        try { await service.SyncAsync(accounts[0], new() { Puuid = "self" }, "fixture", true, null, canceled.Token, 2); throw new Exception("Canceled batch continued."); } catch (OperationCanceledException) { }
        Check(details == before, "Stopping a combined batch must prevent later detail calls.");
    }
}
