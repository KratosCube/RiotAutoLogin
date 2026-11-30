using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace RiotAutoLogin.Services;

internal static class PerformanceParser
{
    internal static string Text(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    internal static int Number(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    internal static PerformanceMatch Match(JsonElement json, string id, string puuid)
    {
        if (Text(json.GetProperty("metadata"), "matchId") != id) throw new InvalidOperationException("Riot returned a different match.");
        var info = json.GetProperty("info");
        var match = new PerformanceMatch { Id = id, Started = info.GetProperty("gameCreation").GetInt64() / 1000,
            Seconds = Number(info, "gameDuration"), Queue = Number(info, "queueId"), Patch = string.Join(".", Text(info, "gameVersion").Split('.').Take(2)) };
        if (match.Seconds <= 0) throw new InvalidOperationException("Match duration is unavailable.");
        foreach (var p in info.GetProperty("participants").EnumerateArray())
        {
            var player = new PerformancePlayer { Id = Number(p, "participantId"), Team = Number(p, "teamId"), Puuid = Text(p, "puuid"),
                Name = Text(p, "riotIdGameName") + (Text(p, "riotIdTagline") is { Length: > 0 } tag ? "#" + tag : ""),
                Champion = Text(p, "championName"), Role = Text(p, "teamPosition"), Win = Flag(p, "win"),
                Kills = Number(p, "kills"), Deaths = Number(p, "deaths"), Assists = Number(p, "assists"),
                Cs = Number(p, "totalMinionsKilled") + Number(p, "neutralMinionsKilled"), Damage = Number(p, "totalDamageDealtToChampions"),
                Gold = Number(p, "goldEarned"), Vision = Number(p, "visionScore") };
            for (int i = 0; i <= 6; i++) if (Number(p, "item" + i) is > 0 and var item) player.Items.Add(item);
            if (p.TryGetProperty("perks", out var perks) && perks.TryGetProperty("styles", out var styles))
                foreach (var style in styles.EnumerateArray())
                    if (style.TryGetProperty("selections", out var selections))
                        foreach (var rune in selections.EnumerateArray()) if (Number(rune, "perk") is > 0 and var perk) player.Runes.Add(perk);
            match.Players.Add(player);
        }
        if (match.Players.Count(p => p.Puuid == puuid) != 1 || match.Players.Any(p => p.Id <= 0) || match.Players.Select(p => p.Id).Distinct().Count() != match.Players.Count)
            throw new InvalidOperationException("Match participants could not be matched to this account.");
        match.OwnId = match.Players.Single(p => p.Puuid == puuid).Id;
        if (info.TryGetProperty("teams", out var teams))
            foreach (var team in teams.EnumerateArray())
                if (team.TryGetProperty("objectives", out var objectives))
                    match.Objectives.Add($"Team {Number(team, "teamId")}: " + string.Join(" · ", objectives.EnumerateObject().Select(o => $"{o.Name} {Number(o.Value, "kills")}")));
        return match;
    }

    internal static PerformanceTimeline Timeline(JsonElement json, PerformanceMatch match)
    {
        if (Text(json.GetProperty("metadata"), "matchId") != match.Id) throw new InvalidOperationException("Riot returned a different timeline.");
        var own = match.Own;
        var opponents = match.Players.Where(p => p.Team != own.Team && p.Role == own.Role && own.Role.Length > 0).ToArray();
        var result = new PerformanceTimeline { Status = opponents.Length == 1 ? "Compared with the opponent in the same team position." : "Role opponent unavailable; lane differences cannot be calculated for this match." };
        foreach (var frame in json.GetProperty("info").GetProperty("frames").EnumerateArray())
        {
            int timestamp = Number(frame, "timestamp"), minute = timestamp / 60000;
            if (timestamp <= match.Seconds * 1000L && timestamp % 60000 <= 15000 && opponents.Length == 1 &&
                frame.TryGetProperty("participantFrames", out var players) && players.TryGetProperty(own.Id.ToString(), out var a) &&
                players.TryGetProperty(opponents[0].Id.ToString(), out var b) && HasFrame(a) && HasFrame(b))
                result.Lane.Add(new LaneFrame { Minute = minute, Seconds = timestamp / 1000, Gold = Number(a, "totalGold") - Number(b, "totalGold"),
                    Cs = Number(a, "minionsKilled") + Number(a, "jungleMinionsKilled") - Number(b, "minionsKilled") - Number(b, "jungleMinionsKilled"),
                    Xp = Number(a, "xp") - Number(b, "xp") });
            if (frame.TryGetProperty("events", out var events))
                foreach (var e in events.EnumerateArray())
                {
                    string type = Text(e, "type");
                    if (type is not ("CHAMPION_KILL" or "ELITE_MONSTER_KILL" or "BUILDING_KILL" or "ITEM_PURCHASED")) continue;
                    int at = Number(e, "timestamp");
                    string actor = match.Players.FirstOrDefault(p => p.Id == Number(e, type == "ITEM_PURCHASED" ? "participantId" : "killerId"))?.Champion ?? "Team";
                    string detail = type switch { "CHAMPION_KILL" => "killed " + (match.Players.FirstOrDefault(p => p.Id == Number(e, "victimId"))?.Champion ?? "champion"),
                        "ELITE_MONSTER_KILL" => Text(e, "monsterType") + " " + Text(e, "monsterSubType"), "BUILDING_KILL" => Text(e, "buildingType"), _ => "purchased item " + Number(e, "itemId") };
                    if (type != "ITEM_PURCHASED" || Number(e, "participantId") == own.Id)
                        result.Events.Add($"{at / 60000:00}:{at / 1000 % 60:00}  {actor} · {detail}");
                }
        }
        result.Lane = result.Lane.GroupBy(f => f.Minute).Select(g => g.First()).OrderBy(f => f.Minute).ToList();
        return result;
    }
    private static bool HasFrame(JsonElement f) => new[] { "totalGold", "minionsKilled", "jungleMinionsKilled", "xp" }.All(k => f.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number);
}
