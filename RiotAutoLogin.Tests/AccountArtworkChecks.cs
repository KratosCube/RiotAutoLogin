using System.Text.Json;
using RiotAutoLogin.Models;

internal static class AccountArtworkChecks
{
    internal static void Run()
    {
        void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
        var history = new PerformanceHistory { Puuid = "self" };
        for (int i = 0; i < 10; i++)
        {
            string id = "EUW1_" + i;
            history.Games[id] = new PerformanceMatch { Id = id, Seconds = 1800, OwnId = 2, Players = new()
            {
                new() { Id = 1, Puuid = "opponent", Champion = "Zed" },
                new() { Id = 2, Puuid = "self", Champion = i < 7 ? "Ahri" : "Lux" }
            } };
        }
        // A reduced projection must tolerate and skip the full history's other fields.
        history.Timelines["EUW1_0"] = new PerformanceTimeline();
        var parsed = JsonSerializer.Deserialize<AccountArtworkHistory>(JsonSerializer.Serialize(history))!;
        Check(parsed.MostPlayed() == new AccountArtworkProfile("Ahri", 7, 10), "Artwork must reflect this account's own games, never opponents or the inspected player.");
        parsed.Games["EUW1_0"].Players[1].Puuid = "other-account";
        parsed.Games["EUW1_1"].Players.Add(new AccountArtworkPlayer { Id = 2, Champion = "Wrong" });
        parsed.Games["EUW1_2"].OwnId = 99;
        parsed.Games["EUW1_3"].Seconds = 0;
        parsed.Games["EUW1_4"].Id = "mismatched-id";
        Check(parsed.MostPlayed() == new AccountArtworkProfile("Lux", 3, 5), "Unusable and foreign-account records must not influence the artwork.");
        Check(new AccountArtworkHistory().MostPlayed() == null, "Empty history must not invent a favourite champion.");
        var broken = JsonSerializer.Deserialize<AccountArtworkHistory>("{\"Games\":null}")!;
        Check(broken.MostPlayed() == null, "Missing history must keep the fallback.");
        Console.WriteLine("Account artwork: projected saved history, owner identity, unusable games and honest empty-history fallback passed.");
    }
}
