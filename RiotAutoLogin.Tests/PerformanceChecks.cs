using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

internal static class PerformanceChecks
{
    private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static JsonElement MatchJson(string id, string own = "self", int seconds = 1800) => JsonSerializer.SerializeToElement(new
    {
        metadata = new { matchId = id }, info = new
        {
            gameCreation = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds(), gameDuration = seconds, queueId = 420, gameVersion = "16.23.1",
            participants = Enumerable.Range(1, 10).Select(i => new
            {
                participantId = i, teamId = i <= 5 ? 100 : 200, puuid = i == 1 ? own : "player-" + i, riotIdGameName = "Player" + i, riotIdTagline = "TAG",
                championName = i == 1 ? "Ahri" : "Orianna", teamPosition = i % 5 == 1 ? "MIDDLE" : "OTHER-" + i,
                win = i <= 5, kills = i, deaths = 2, assists = 3, totalMinionsKilled = 160, neutralMinionsKilled = 20,
                totalDamageDealtToChampions = 21000, goldEarned = 13000, visionScore = 22, item0 = 3020, item1 = 0,
                perks = new { styles = new[] { new { selections = new[] { new { perk = 8112 }, new { perk = 8139 } } } } }
            }),
            teams = new[] { new { teamId = 100, objectives = new { dragon = new { kills = 3 }, baron = new { kills = 1 } } } }
        }
    });
    internal static JsonElement TimelineJson(string id, int offset = 0) => JsonSerializer.SerializeToElement(new
    {
        metadata = new { matchId = id }, info = new
        {
            frames = new[] { 0, 10, 15, 20 }.Select(minute => new
            {
                timestamp = minute * 60000 + offset,
                participantFrames = new Dictionary<string, object>
                {
                    ["1"] = new { totalGold = 1000 + minute * 400, minionsKilled = minute * 8, jungleMinionsKilled = 0, xp = minute * 500 },
                    ["6"] = new { totalGold = 1000 + minute * 350, minionsKilled = minute * 7, jungleMinionsKilled = minute, xp = minute * 480 }
                },
                events = new object[] { new { type = "CHAMPION_KILL", timestamp = minute * 60000, killerId = 1, victimId = 6 }, new { type = "ITEM_PURCHASED", timestamp = minute * 60000, participantId = 1, itemId = 3020 } }
            })
        }
    });

    internal static async Task Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "performance-checks-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            var input = new[] { double.NaN, 1.0, 2.0, double.PositiveInfinity, 4.0, 1e20, 1.0, double.NaN };
            foreach (int window in new[] { 0, 1, 3, 5, 20 })
            {
                var actual = PerformanceAnalysis.Rolling(input, window);
                for (int i = 0; i < input.Length; i++)
                {
                    var known = input.Skip(Math.Max(0, i - window + 1)).Take(Math.Min(window, i + 1)).Where(double.IsFinite).ToArray();
                    double expected = known.Length == 0 ? double.NaN : known.Average();
                    Check(double.IsNaN(expected) ? double.IsNaN(actual[i]) : actual[i] == expected, "Allocation-free rolling means must preserve missing samples, window bounds and arithmetic order.");
                }
            }
            var match = PerformanceParser.Match(MatchJson("EUW1_1"), "EUW1_1", "self");
            Check(match.Own.Champion == "Ahri" && match.Players.Count == 10 && match.Own.Cs == 180 && match.CsPerMinute == 6, "Match parsing must preserve all ten participants, jungle CS and duration.");
            Check(match.Own.Items.SequenceEqual(new[] { 3020 }) && match.Own.Runes.SequenceEqual(new[] { 8112, 8139 }), "Builds and perk selections must be parsed without zero slots.");
            Check(Math.Abs(match.KillParticipation!.Value - 100 * 4.0 / 15) < .001, "KP must use own-team kills.");
            Check(match.Objectives.Single().Contains("dragon 3"), "Objectives must remain attached to their team.");
            try { PerformanceParser.Match(MatchJson("EUW1_other"), "EUW1_1", "self"); throw new Exception("Mismatched match accepted."); } catch (InvalidOperationException) { }
            try { PerformanceParser.Match(MatchJson("EUW1_1"), "EUW1_1", "absent"); throw new Exception("Wrong player accepted."); } catch (InvalidOperationException) { }
            var timeline = PerformanceParser.Timeline(TimelineJson(match.Id), match);
            Check(timeline.Lane.Single(f => f.Minute == 10).Gold == 500 && timeline.Lane.Single(f => f.Minute == 15).Xp == 300, "Early game must compare the matching enemy role at the exact minute.");
            Check(timeline.Lane.Single(f => f.Minute == 10).Cs == 0, "Early CS must include jungle minions on both sides.");
            Check(timeline.Events.Any(e => e.Contains("purchased item 3020")) && timeline.Events.Any(e => e.Contains("killed Orianna")), "Timeline must include purchases and kills.");
            Check(PerformanceParser.Timeline(TimelineJson(match.Id, 1000), match).Lane.Single(f => f.Minute == 10).Seconds == 601, "Real Riot frames a second after the minute must retain their timestamp without interpolation.");
            match.Seconds = 700;
            Check(!PerformanceParser.Timeline(TimelineJson(match.Id), match).Lane.Any(f => f.Minute == 15), "Short games cannot invent a 15-minute checkpoint.");
            match.Own.Role = "";
            Check(PerformanceParser.Timeline(TimelineJson(match.Id), match).Lane.Count == 0, "Unknown role must be unavailable, not a random opponent.");
            match = PerformanceParser.Match(MatchJson("EUW1_1"), "EUW1_1", "self");
            var other = PerformanceParser.Match(MatchJson("EUW1_2"), "EUW1_2", "self");
            match.Seconds = 600; other.Seconds = 1800; match.Own.Cs = other.Own.Cs = 100;
            Check(PerformanceAnalysis.Totals(new[] { match, other }).Cs == 5, "CS/min must be duration-weighted.");
            var now = DateTimeOffset.UtcNow; match.Started = now.AddDays(-30).ToUnixTimeSeconds(); other.Started = now.AddDays(-31).ToUnixTimeSeconds();
            Check(PerformanceAnalysis.Select(new[] { match, other }, new(420), now).Length == 1 && PerformanceAnalysis.Select(new[] { match, other }, new(420), now, true).Length == 1, "Adjacent comparison periods must not overlap.");
            Check(PerformanceAnalysis.Select(new[] { match }, new(440), now).Length == 0 && PerformanceAnalysis.Select(new[] { match }, new(420, Champion: "Syndra"), now).Length == 0, "Queue and champion filters must be local and exact.");
            other.Own.Role = "UTILITY";
            Check(PerformanceAnalysis.Champions(new[] { match, other }).Length == 2, "Champion rows must keep roles separate.");
            Check(PerformanceAnalysis.Rolling(new double[] { 1, 2, 3, 4, 5, 6 }).Last() == 4, "Rolling form must use the trailing five games.");
            var account = new Account { GameName = "Fixture", TagLine = "TAG", Region = "euw1" };
            var history = new PerformanceHistory(); var store = new PerformanceStore(Path.Combine(directory, "history"));
            int calls = 0, detailCalls = 0, timelineCalls = 0; bool failed = false;
            Task<JsonElement?> Get(string url, string key, CancellationToken token)
            {
                token.ThrowIfCancellationRequested(); calls++;
                if (url.Contains("/by-riot-id/")) return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { gameName = "Fixture", tagLine = "TAG", puuid = "self" }));
                if (url.Contains("/ids?")) return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new[] { "EUW1_1", "EUW1_2" }));
                if (url.EndsWith("/timeline")) { timelineCalls++; return Task.FromResult<JsonElement?>(TimelineJson("EUW1_1")); }
                detailCalls++; if (failed && url.EndsWith("EUW1_2")) throw new HttpRequestException("interrupted");
                return Task.FromResult<JsonElement?>(MatchJson(url.Split('/').Last()));
            }
            var service = new PerformanceService(Get, store); failed = true;
            try { await service.SyncAsync(account, history, "key", false, null, default); throw new Exception("Failure swallowed."); } catch (HttpRequestException) { }
            Check(store.Load(AnnualCsStore.Identity(account)).Games.Count == 1 && history.OlderOffset == 0, "An interrupted import must checkpoint each completed game without advancing the page.");
            failed = false; await service.SyncAsync(account, history, "key", false, null, default);
            int savedCalls = detailCalls;
            await service.SyncAsync(account, history, "key", false, null, default);
            Check(detailCalls == savedCalls && history.Games.Count == 2, "Repeat imports must skip saved match details.");
            Check(timelineCalls == 0, "Import must never eagerly fetch timelines.");
            await service.TimelineAsync(account, history, history.Games["EUW1_1"], "key", default);
            await service.TimelineAsync(account, history, history.Games["EUW1_1"], "key", default);
            Check(timelineCalls == 1 && store.Load(AnnualCsStore.Identity(account)).Timelines.Count == 1, "Opening the same timeline twice must cost one call, including after restart.");
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { await service.SyncAsync(account, history, "key", false, null, cancel.Token); throw new Exception("Cancellation swallowed."); } catch (OperationCanceledException) { }
            var historyPath = Directory.GetFiles(Path.Combine(directory, "history"), "*.json").Single();
            File.WriteAllText(historyPath, "broken-history");
            try { store.Load(AnnualCsStore.Identity(account)); throw new Exception("Corrupt history accepted."); } catch (JsonException) { }
            Check(File.ReadAllText(historyPath) == "broken-history", "A read failure must preserve the original file.");
            await Transport(directory);
            await MatchReviewChecks.Run(directory);
            Console.WriteLine("Performance checks passed: parsing, early checkpoints, weighted metrics, filtering, comparison, resumable import, deduplication, lazy timeline, persistent cache and shared API limits.");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static async Task Transport(string directory)
    {
        var now = DateTimeOffset.UtcNow; var waits = new List<TimeSpan>(); int requests = 0;
        using var http = new HttpClient(new Handler(_ => { requests++; return new(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true}") }; }));
        string cachePath = Path.Combine(directory, "responses");
        var client = new RiotApiClient(http, () => now, cache: new RiotResponseCache(cachePath));
        const string url = "https://europe.api.riotgames.com/lol/match/v5/matches/EUW1_1";
        await Task.WhenAll(client.GetAsync(url, "key"), client.GetAsync(url, "key"));
        Check(requests == 1, "Concurrent consumers must coalesce into one match request.");
        var restored = new RiotApiClient(http, () => now, cache: new RiotResponseCache(cachePath));
        await restored.GetAsync(url, "key");
        Check(requests == 1, "Immutable match cache must survive restart.");
        var first = new RiotProcessBudget(Path.Combine(directory, "budget")); var second = new RiotProcessBudget(Path.Combine(directory, "budget"));
        string keyId = RiotApiClient.KeyId("test-secret");
        for (int i = 0; i < 15; i++) Check(await (i % 2 == 0 ? first : second).ReserveAsync(keyId, now, default) == TimeSpan.Zero, "Initial shared burst should fit the conservative budget.");
        Check(await second.ReserveAsync(keyId, now, default) >= TimeSpan.FromSeconds(1), "Independent app instances must share the same short window.");
        now = now.AddSeconds(2);
        await first.PauseAsync(keyId, now.AddSeconds(30), default);
        Check(await second.ReserveAsync(keyId, now, default) >= TimeSpan.FromSeconds(30), "429 cooldown must survive another client instance.");
        Check(!string.Join("", Directory.GetFiles(Path.Combine(directory, "budget")).Select(File.ReadAllText)).Contains("test-secret"), "Budget ledger must never persist the API key.");
        now = now.AddSeconds(31);
        for (int batch = 0; batch < 5; batch++)
        {
            for (int i = 0; i < 15; i++) Check(await first.ReserveAsync(keyId, now, default) == TimeSpan.Zero, "Shared long window should admit only its remaining quota.");
            now = now.AddSeconds(2);
        }
        Check(await second.ReserveAsync(keyId, now, default) > TimeSpan.FromSeconds(60), "The two-minute quota must span multiple client instances.");
        File.WriteAllText(Directory.GetFiles(Path.Combine(directory, "budget")).Single(), "broken");
        Check(await first.ReserveAsync(keyId, now, default) >= TimeSpan.FromSeconds(120), "Corrupt budget state must fail closed with a cooldown.");
        int count = 0;
        using var limited = new HttpClient(new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
            response.Headers.TryAddWithoutValidation("X-Method-Rate-Limit", "2:60");
            response.Headers.TryAddWithoutValidation("X-Method-Rate-Limit-Count", (++count).ToString() + ":60");
            return response;
        }));
        var throttled = new RiotApiClient(limited, () => now, (wait, token) => { token.ThrowIfCancellationRequested(); waits.Add(wait); now += wait; return Task.CompletedTask; });
        for (int i = 0; i < 3; i++) await throttled.GetAsync(url + i, "key");
        Check(waits.Sum(w => w.TotalSeconds) >= 60, "Server method headers must constrain calls across different match IDs.");
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(respond(request));
    }
}
