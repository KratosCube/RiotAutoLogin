using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.Text.Json;

internal static class MatchReviewChecks
{
    private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static async Task Run(string directory)
    {
        var match = PerformanceParser.Match(PerformanceChecks.MatchJson("EUW1_review"), "EUW1_review", "self");
        Check(match.DetailVersion == 2 && match.Own.PhysicalDamage == null, "Missing optional damage must remain unavailable, not zero.");
        var legacy = JsonSerializer.Deserialize<PerformanceMatch>("""
            {"Id":"legacy","Seconds":1800,"OwnId":1,"Players":[{"Id":1,"Team":100,"Champion":"Ahri","Role":"MIDDLE","Cs":180,"Damage":21000}]}
            """)!;
        Check(legacy.DetailVersion == 0 && legacy.Own.DeadSeconds == null, "Old history must deserialize without fabricated detailed fields.");
        Check(MatchReview.Stats(legacy, legacy.Own, null).Single(s => s.Metric == "Time dead").Value == "—", "Legacy missing values must display as unavailable.");
        var timelineJson = JsonSerializer.SerializeToElement(new
        {
            metadata = new { matchId = match.Id }, info = new
            {
                frames = new[] { 900000, 600500, 1200500 }.Select(time => new
                {
                    timestamp = time,
                    participantFrames = Enumerable.Range(1, 10).ToDictionary(i => i.ToString(), i => new
                    {
                        totalGold = (i <= 5 ? 5000 : 4500) + time / 1000, minionsKilled = i <= 5 ? 80 : 70,
                        jungleMinionsKilled = i <= 5 ? 0 : 2, xp = i <= 5 ? 6000 : 5700, level = 9
                    }),
                    events = new object[]
                    {
                        new { type = "CHAMPION_KILL", timestamp = time, killerId = 6, victimId = 1, assistingParticipantIds = new[] { 2, 7 } },
                        new { type = "ITEM_PURCHASED", timestamp = time, participantId = 2, itemId = 3020 },
                        new { type = "ITEM_SOLD", timestamp = time, participantId = 1, itemId = 1056 },
                        new { type = "ITEM_UNDO", timestamp = time, participantId = 1, beforeId = 3020, afterId = 0 },
                        new { type = "SKILL_LEVEL_UP", timestamp = time, participantId = 1, skillSlot = 4 },
                        new { type = "WARD_PLACED", timestamp = time, creatorId = 1, wardType = "YELLOW_TRINKET" },
                        new { type = "ELITE_MONSTER_KILL", timestamp = time, killerId = 6, killerTeamId = 200, monsterType = "DRAGON" },
                        new { type = "BUILDING_KILL", timestamp = time, killerId = 0, teamId = 100, buildingType = "TOWER_BUILDING", laneType = "MID_LANE" }
                    }
                })
            }
        });
        var timeline = PerformanceParser.Timeline(timelineJson, match);
        Check(timeline.DetailVersion == 2 && timeline.Frames.Select(f => f.Seconds).SequenceEqual(new[] { 600, 900, 1200 }), "Frames must be ordered using actual recorded timestamps.");
        Check(timeline.Frames[0].BlueGold - timeline.Frames[0].RedGold == 2500, "Team economy must sum all five actual player frames.");
        Check(timeline.Frames[0].Players.Single(p => p.Id == 1).Cs == 80, "Frame CS must include lane and jungle minions.");
        Check(timeline.Plays.Count(p => p.Category == "Items") == 9 && timeline.Plays.Any(p => p.Actor == 2 && p.Item == 3020), "Enriched events must retain other players' purchases and item undo/sale events.");
        Check(timeline.Plays.First(p => p.Kind == "CHAMPION_KILL").Involves(1) && timeline.Plays.First(p => p.Kind == "CHAMPION_KILL").Involves(2), "Selected-player combat includes deaths and assists, not only kills.");
        Check(timeline.Plays.All(p => p.Kind != "BUILDING_KILL" || p.Team == 200), "A building's teamId is the destroyed team, not the scoring team.");
        Check(timeline.Plays.Any(p => p.Kind == "WARD_PLACED" && p.Actor == 1) && timeline.Plays.Any(p => p.Kind == "SKILL_LEVEL_UP" && p.Skill == 4), "Ward creator and skill slot must be attached to the right player.");
        var partial = PerformanceParser.Timeline(PerformanceChecks.TimelineJson(match.Id), match);
        Check(partial.Frames.All(f => f.BlueGold == null && f.RedGold == null), "Incomplete team frames cannot invent partial team totals.");
        Check(MatchReview.RoleOpponent(match, match.Own)?.Id == 6, "A unique enemy on the same role must be selected.");
        match.Players.Single(p => p.Id == 7).Role = "MIDDLE";
        Check(MatchReview.RoleOpponent(match, match.Own) == null, "Ambiguous role opponents must stay unavailable.");

        var games = new List<PerformanceMatch>();
        PerformanceMatch Game(string id, string champion, bool win, int index, string enemy = "Zed", int queue = 420, string role = "MIDDLE")
        {
            return new() { Id = id, Seconds = 1800, Queue = queue, OwnId = 1, Started = 1000 + index,
                Players = new() { new() { Id = 1, Team = 100, Champion = champion, Role = role, Win = win }, new() { Id = 6, Team = 200, Champion = enemy, Role = role } } };
        }
        for (int i = 0; i < 10; i++) games.Add(Game("Ahri-" + i, "Ahri", i < 7, i));
        games.Add(Game("one-game", "Lux", true, 11));
        games.Add(Game("other-queue", "Lux", true, 12, queue: 440));
        games.Add(Game("other-role", "Lux", true, 13, role: "UTILITY"));
        var shortGame = Game("too-short", "Lux", true, 14); shortGame.Seconds = 120; games.Add(shortGame);
        games.Add(games[0]);
        var picks = MatchReview.Recommend(games, 420, "MIDDLE", "Zed");
        Check(picks.Length == 2 && picks[0].Champion == "Ahri" && picks[0].Games == 10 && picks[1].Games == 1, "One win cannot outrank supported history; queues, roles, duplicates and short games must be isolated.");
        Check(picks[0].MatchupGames == 10 && picks[0].MatchupWinRate == 70, "Matchups must count only unique same-role opponents.");
        var absent = MatchReview.Recommend(games, 420, "MIDDLE", "Syndra");
        Check(absent.All(p => p.MatchupGames == 0 && p.MatchupWinRate == null && p.Reason.Contains("no matchup bonus")), "Missing matchup data must not fabricate a counterpick bonus.");
        Check(MatchReview.Recommend(games, 420, "").Length == 0, "Recommendations require a specific known role.");
        var shortReview = Game("short-review", "Ahri", false, 15); shortReview.Seconds = 120;
        var notes = MatchReview.Insights(shortReview, games);
        Check(notes.Any(n => n.Title == "Short game") && notes.All(n => n.Title != "Farming compared with your history"), "Short games cannot receive full-match coaching comparisons even when a baseline exists.");
        var interval = MatchReview.WinInterval(1, 1);
        Check(interval.Lower > 20 && interval.Lower < 21 && interval.Upper > 99.9 && picks[1].Upper - picks[1].Lower > 70, "A one-game win rate must retain a wide Wilson uncertainty interval.");
        var zeros = MatchReview.WinInterval(0, 20);
        Check(zeros.Lower == 0 && zeros.Upper > 16 && zeros.Upper < 17, "Zero wins must still show uncertainty rather than a zero-width interval.");
        Check(picks.All(p => p.Score >= 0 && p.Score <= 100 && p.Reason.Contains("not your next-game")), "Heuristic scores must stay bounded and clearly distinguished from forecasts.");
        var scale = ChartScale.Create(new[] { -410.0, 830.0, double.NaN, double.PositiveInfinity });
        Check(scale.Minimum <= -410 && scale.Maximum >= 830 && scale.Ticks().Contains(0), "A difference chart must include zero and readable ticks covering its finite data.");
        var percent = ChartScale.Create(new[] { 0.0, 100 }, minimum: 0, maximum: 100);
        Check(percent.Minimum == 0 && percent.Maximum == 100 && percent.Step == 20, "Win-rate axes must stay at 0–100 percent.");
        var flat = ChartScale.Create(new[] { 0.0 });
        Check(flat.Maximum > flat.Minimum && flat.Ticks().All(double.IsFinite), "Flat or single-point charts must have a nonzero finite range.");
        Check(PerformanceAnalysis.Rolling(new[] { double.NaN, 4.0, 6.0 })[2] == 5 && double.IsNaN(PerformanceAnalysis.Rolling(new[] { double.NaN })[0]), "Rolling means must ignore missing values without inventing zero.");

        var account = new Account { GameName = "Fixture", TagLine = "TAG", Region = "euw1" };
        var store = new PerformanceStore(Path.Combine(directory, "enrichment"));
        var history = new PerformanceHistory { Puuid = "self" };
        legacy.Id = "EUW1_legacy"; history.Games[legacy.Id] = legacy;
        int detailCalls = 0, timelineCalls = 0;
        Task<JsonElement?> Get(string url, string key, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (url.EndsWith("/timeline")) { timelineCalls++; return Task.FromResult<JsonElement?>(PerformanceChecks.TimelineJson(legacy.Id)); }
            detailCalls++; return Task.FromResult<JsonElement?>(PerformanceChecks.MatchJson(legacy.Id));
        }
        var service = new PerformanceService(Get, store);
        var enriched = await service.EnrichMatchAsync(account, history, legacy, "key", default);
        await service.EnrichMatchAsync(account, history, enriched, "key", default);
        Check(detailCalls == 1 && history.Games[legacy.Id].DetailVersion == 2 && store.Load(AnnualCsStore.Identity(account)).Games.Count == 1, "Explicit enrichment must update one saved match once, without a history fan-out.");
        history.Timelines[legacy.Id] = new() { Events = new() { "legacy event" } };
        await service.TimelineAsync(account, history, enriched, "key", default);
        await service.TimelineAsync(account, history, enriched, "key", default);
        Check(timelineCalls == 1 && history.Timelines[legacy.Id].DetailVersion == 2, "Legacy timeline upgrade is explicit and subsequent opens make no requests.");
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        try { await service.EnrichMatchAsync(account, history, legacy, "key", cancel.Token); throw new Exception("Canceled enrichment was accepted."); } catch (OperationCanceledException) { }
        Check(detailCalls == 1, "Cancellation cannot spend another enrichment call.");
        string blockedPath = Path.Combine(directory, "blocked-store"); File.WriteAllText(blockedPath, "occupied by a file");
        var blockedStore = new PerformanceStore(blockedPath);
        var previousTimeline = new PerformanceTimeline { Events = new() { "keep legacy timeline" } };
        var blockedHistory = new PerformanceHistory { Puuid = "self", Games = new() { [legacy.Id] = legacy }, Timelines = new() { [legacy.Id] = previousTimeline } };
        var blockedService = new PerformanceService(Get, blockedStore);
        try { await blockedService.EnrichMatchAsync(account, blockedHistory, legacy, "key", default); throw new Exception("A failed enrichment write was reported as success."); } catch (IOException) { }
        Check(ReferenceEquals(blockedHistory.Games[legacy.Id], legacy), "Failed enrichment persistence must restore the original in-memory match.");
        try { await blockedService.TimelineAsync(account, blockedHistory, legacy, "key", default); throw new Exception("A failed timeline write was reported as success."); } catch (IOException) { }
        Check(ReferenceEquals(blockedHistory.Timelines[legacy.Id], previousTimeline), "A failed legacy timeline upgrade must retain the saved legacy copy.");

        var cachePath = Path.Combine(directory, "offline-enrichment");
        var cache = new RiotResponseCache(cachePath);
        var rawUri = new Uri("https://europe.api.riotgames.com/lol/match/v5/matches/" + legacy.Id);
        cache.Save(rawUri, PerformanceChecks.MatchJson(legacy.Id));
        int networkCalls = 0;
        using var offlineHttp = new System.Net.Http.HttpClient(new OfflineHandler(() => networkCalls++));
        var offlineClient = new RiotApiClient(offlineHttp, cache: cache);
        var cachedService = new PerformanceService(offlineClient.GetAsync, store);
        var cachedHistory = new PerformanceHistory { Puuid = "self", Games = new() { [legacy.Id] = legacy } };
        await cachedService.EnrichMatchAsync(account, cachedHistory, legacy, "key", default);
        Check(networkCalls == 0 && cachedHistory.Games[legacy.Id].DetailVersion == 2, "An available raw response must enrich the old match entirely offline, before using request budget.");
        var combinedHistory = new PerformanceHistory { Puuid = "self", Games = new() { [legacy.Id] = legacy } };
        int beforeDetail = detailCalls, beforeTimeline = timelineCalls;
        await service.CompleteAnalysisAsync(account, combinedHistory, legacy, "key", default);
        await service.CompleteAnalysisAsync(account, combinedHistory, combinedHistory.Games[legacy.Id], "key", default);
        Check(detailCalls == beforeDetail + 1 && timelineCalls == beforeTimeline + 1 && combinedHistory.Timelines[legacy.Id].DetailVersion == 2,
            "The single complete-analysis action must fetch each missing selected-game resource once and make no requests when revisited.");
        Console.WriteLine("Match review checks passed: optional fields, team economy, real frames, events, legacy enrichment, sample-aware recommendations, Wilson intervals and chart scales.");
    }

    private sealed class OfflineHandler(Action attempt) : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken token)
        { attempt(); throw new System.Net.Http.HttpRequestException("Network is unavailable in this cache-only fixture."); }
    }
}
