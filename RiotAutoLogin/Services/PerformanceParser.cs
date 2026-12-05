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
    internal static int? Optional(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n >= 0 ? n : null;
    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    internal static PerformanceMatch Match(JsonElement json, string id, string? puuid)
    {
        if (Text(json.GetProperty("metadata"), "matchId") != id) throw new InvalidOperationException("Riot returned a different match.");
        var info = json.GetProperty("info");
        var match = new PerformanceMatch { DetailVersion = 2, Id = id, Started = info.GetProperty("gameCreation").GetInt64() / 1000,
            Seconds = Number(info, "gameDuration"), Queue = Number(info, "queueId"), Patch = string.Join(".", Text(info, "gameVersion").Split('.').Take(2)),
            Map = Optional(info, "mapId"), Mode = Text(info, "gameMode") };
        if (match.Seconds <= 0) throw new InvalidOperationException("Match duration is unavailable.");
        foreach (var p in info.GetProperty("participants").EnumerateArray())
        {
            var player = new PerformancePlayer { Id = Number(p, "participantId"), Team = Number(p, "teamId"), Puuid = Text(p, "puuid"),
                Name = Text(p, "riotIdGameName") + (Text(p, "riotIdTagline") is { Length: > 0 } tag ? "#" + tag : ""),
                Champion = Text(p, "championName"), Role = Text(p, "teamPosition"), Win = Flag(p, "win"),
                Kills = Number(p, "kills"), Deaths = Number(p, "deaths"), Assists = Number(p, "assists"),
                Cs = Number(p, "totalMinionsKilled") + Number(p, "neutralMinionsKilled"), Damage = Number(p, "totalDamageDealtToChampions"),
                Gold = Number(p, "goldEarned"), Vision = Number(p, "visionScore"),
                PhysicalDamage = Optional(p, "physicalDamageDealtToChampions"), MagicDamage = Optional(p, "magicDamageDealtToChampions"),
                TrueDamage = Optional(p, "trueDamageDealtToChampions"), DamageTaken = Optional(p, "totalDamageTaken"),
                ObjectiveDamage = Optional(p, "damageDealtToObjectives"), TurretDamage = Optional(p, "damageDealtToTurrets"),
                Healing = Optional(p, "totalHealsOnTeammates"), Shielding = Optional(p, "totalDamageShieldedOnTeammates"),
                WardsPlaced = Optional(p, "wardsPlaced"), WardsKilled = Optional(p, "wardsKilled"), ControlWards = Optional(p, "visionWardsBoughtInGame"),
                CcSeconds = Optional(p, "timeCCingOthers"), DeadSeconds = Optional(p, "totalTimeSpentDead"), Level = Optional(p, "champLevel"),
                Spell1 = Optional(p, "summoner1Id"), Spell2 = Optional(p, "summoner2Id") };
            for (int i = 0; i <= 6; i++) if (Number(p, "item" + i) is > 0 and var item) player.Items.Add(item);
            if (p.TryGetProperty("perks", out var perks) && perks.TryGetProperty("styles", out var styles))
                foreach (var style in styles.EnumerateArray())
                    if (style.TryGetProperty("selections", out var selections))
                        foreach (var rune in selections.EnumerateArray()) if (Number(rune, "perk") is > 0 and var perk) player.Runes.Add(perk);
            match.Players.Add(player);
        }
        if (puuid != null && match.Players.Count(p => p.Puuid == puuid) != 1 || match.Players.Any(p => p.Id <= 0) || match.Players.Select(p => p.Id).Distinct().Count() != match.Players.Count)
            throw new InvalidOperationException("Match participants could not be matched to this account.");
        if (puuid != null) match.OwnId = match.Players.Single(p => p.Puuid == puuid).Id;
        if (info.TryGetProperty("teams", out var teams))
            foreach (var team in teams.EnumerateArray())
                if (team.TryGetProperty("objectives", out var objectives))
                    match.Objectives.Add($"Team {Number(team, "teamId")}: " + string.Join(" · ", objectives.EnumerateObject().Select(o => $"{o.Name} {Number(o.Value, "kills")}")));
        return match;
    }

    internal static PerformanceTimeline Timeline(JsonElement json, PerformanceMatch match)
    {
        if (Text(json.GetProperty("metadata"), "matchId") != match.Id) throw new InvalidOperationException("Riot returned a different timeline.");
        var own = match.OwnId == 0 ? null : match.Own;
        var opponent = own == null ? null : MatchReview.RoleOpponent(match, own);
        var result = new PerformanceTimeline { DetailVersion = 2, MapDetailVersion = 1, Status = own == null ? "Replay event timeline." : opponent != null ? "Compared with the opponent in the same team position." : "Role opponent unavailable; lane differences cannot be calculated for this match." };
        foreach (var frame in json.GetProperty("info").GetProperty("frames").EnumerateArray())
        {
            if (Optional(frame, "timestamp") is not { } timestamp) continue;
            int minute = timestamp / 60000;
            if (timestamp >= 0 && timestamp <= match.Seconds * 1000L && frame.TryGetProperty("participantFrames", out var participantFrames))
            {
                var snapshot = new ReviewFrame { Seconds = timestamp / 1000 };
                foreach (var player in match.Players)
                    if (participantFrames.TryGetProperty(player.Id.ToString(), out var f))
                    {
                        int? lane = Optional(f, "minionsKilled"), jungle = Optional(f, "jungleMinionsKilled");
                        snapshot.Players.Add(new ReviewPlayerFrame { Id = player.Id, Gold = Optional(f, "totalGold"),
                            Cs = lane.HasValue && jungle.HasValue ? lane + jungle : null, Xp = Optional(f, "xp"), Level = Optional(f, "level") });
                    }
                int? TeamGold(int team)
                {
                    var members = match.Players.Where(p => p.Team == team).ToArray();
                    var gold = members.Select(p => snapshot.Players.SingleOrDefault(f => f.Id == p.Id)?.Gold).ToArray();
                    return members.Length > 0 && gold.All(g => g.HasValue) ? gold.Sum(g => g!.Value) : null;
                }
                snapshot.BlueGold = TeamGold(100); snapshot.RedGold = TeamGold(200);
                result.Frames.Add(snapshot);
            }
            if (timestamp >= 0 && timestamp <= match.Seconds * 1000L && timestamp % 60000 <= 15000 && own != null && opponent != null &&
                frame.TryGetProperty("participantFrames", out var players) && players.TryGetProperty(own.Id.ToString(), out var a) &&
                players.TryGetProperty(opponent.Id.ToString(), out var b) && HasFrame(a) && HasFrame(b))
                result.Lane.Add(new LaneFrame { Minute = minute, Seconds = timestamp / 1000, Gold = Number(a, "totalGold") - Number(b, "totalGold"),
                    Cs = Number(a, "minionsKilled") + Number(a, "jungleMinionsKilled") - Number(b, "minionsKilled") - Number(b, "jungleMinionsKilled"),
                    Xp = Number(a, "xp") - Number(b, "xp") });
            if (frame.TryGetProperty("events", out var events))
                foreach (var e in events.EnumerateArray())
                {
                    string type = Text(e, "type");
                    if (Optional(e, "timestamp") is not { } at) continue;
                    if (at < 0 || at > match.Seconds * 1000L) continue;
                    if (type is "CHAMPION_KILL" or "ELITE_MONSTER_KILL" or "BUILDING_KILL" or "TURRET_PLATE_DESTROYED" or
                        "ITEM_PURCHASED" or "ITEM_SOLD" or "ITEM_UNDO" or "ITEM_DESTROYED" or "WARD_PLACED" or "WARD_KILL" or "SKILL_LEVEL_UP")
                    {
                        int actorId = Number(e, type.StartsWith("ITEM_", StringComparison.Ordinal) || type == "SKILL_LEVEL_UP" ? "participantId" : type == "WARD_PLACED" ? "creatorId" : "killerId");
                        int team = match.Players.FirstOrDefault(p => p.Id == actorId)?.Team ?? Number(e, "killerTeamId");
                        if ((type is "BUILDING_KILL" or "TURRET_PLATE_DESTROYED") && team == 0)
                            team = Number(e, "teamId") is 100 ? 200 : Number(e, "teamId") is 200 ? 100 : 0;
                        var play = new ReviewEvent { Seconds = at / 1000, Kind = type, Actor = actorId, Team = team,
                            Victim = Number(e, "victimId"), Item = Number(e, type == "ITEM_UNDO" ? "afterId" : "itemId"), BeforeItem = Number(e, "beforeId"), Skill = Number(e, "skillSlot"),
                            Detail = type switch { "ELITE_MONSTER_KILL" => Text(e, "monsterType") + " " + Text(e, "monsterSubType"),
                                "BUILDING_KILL" => Text(e, "laneType") + " " + Text(e, "buildingType"),
                                "TURRET_PLATE_DESTROYED" => Text(e, "laneType") + " turret plate", "WARD_KILL" or "WARD_PLACED" => Text(e, "wardType"), _ => "" } };
                        play.TimestampMs = at;
                        play.BuildingTeam = Optional(e, "teamId");
                        play.BuildingType = Text(e, "buildingType");
                        play.TowerType = Text(e, "towerType");
                        play.LaneType = Text(e, "laneType");
                        if (e.TryGetProperty("position", out var mapPosition))
                        { play.PositionX = Optional(mapPosition, "x"); play.PositionZ = Optional(mapPosition, "y"); }
                        if (e.TryGetProperty("assistingParticipantIds", out var assists) && assists.ValueKind == JsonValueKind.Array)
                            play.Assists = assists.EnumerateArray().Where(v => v.TryGetInt32(out _)).Select(v => v.GetInt32()).Distinct().ToList();
                        result.Plays.Add(play);
                    }
                    if (type is not ("CHAMPION_KILL" or "ELITE_MONSTER_KILL" or "BUILDING_KILL" or "ITEM_PURCHASED")) continue;
                    string actor = match.Players.FirstOrDefault(p => p.Id == Number(e, type == "ITEM_PURCHASED" ? "participantId" : "killerId"))?.Champion ?? "Team";
                    string detail = type switch { "CHAMPION_KILL" => "killed " + (match.Players.FirstOrDefault(p => p.Id == Number(e, "victimId"))?.Champion ?? "champion"),
                        "ELITE_MONSTER_KILL" => Text(e, "monsterType") + " " + Text(e, "monsterSubType"), "BUILDING_KILL" => Text(e, "buildingType"), _ => "purchased item " + Number(e, "itemId") };
                    if (type != "ITEM_PURCHASED" || own != null && Number(e, "participantId") == own.Id)
                        result.Events.Add($"{at / 60000:00}:{at / 1000 % 60:00}  {actor} · {detail}");
                }
        }
        result.Lane = result.Lane.GroupBy(f => f.Minute).Select(g => g.First()).OrderBy(f => f.Minute).ToList();
        result.Frames = result.Frames.GroupBy(f => f.Seconds).Select(g => g.First()).OrderBy(f => f.Seconds).ToList();
        result.Plays = result.Plays.OrderBy(p => p.Seconds).ToList();
        return result;
    }
    private static bool HasFrame(JsonElement f) => new[] { "totalGold", "minionsKilled", "jungleMinionsKilled", "xp" }.All(k => Optional(f, k).HasValue);
}
