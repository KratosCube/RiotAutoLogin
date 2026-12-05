using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

// Opt-in: only the current client's newest completed game, no historical bulk
// downloads, client launch, account switching or changes to its settings.
internal sealed class ReplayAutoDownload(Func<string,string,string?,CancellationToken,Task<string[]>> request)
{
    private readonly Dictionary<string,DateTimeOffset> attempts=new();
    internal async Task<string> CheckAsync(string folder,CancellationToken token)
    {
        async Task<JsonElement?> Get(string path)
        {
            var r=await request("GET",path,null,token).ConfigureAwait(false);
            if(r.Length<2||r[0]!="200")return null;
            using var json=JsonDocument.Parse(r[1]);return json.RootElement.Clone();
        }
        try
        {
            var phase=await Get("lol-gameflow/v1/gameflow-phase");
            if(phase is not {ValueKind:JsonValueKind.String})return "Auto-download waits for the League client.";
            bool Idle(JsonElement p)=>p.ValueKind==JsonValueKind.String&&p.GetString() is "None" or "Lobby" or "EndOfGame" or "PreEndOfGame" or "WaitingForStats";
            if(!Idle(phase.Value))return "Auto-download resumes after the game.";
            var locale=await Get("riotclient/region-locale");var me=await Get("lol-summoner/v1/current-summoner");
            if(locale==null||me==null)return "Auto-download waits for a signed-in League client.";
            string region=PerformanceParser.Text(locale.Value,"region"),puuid=PerformanceParser.Text(me.Value,"puuid");
            var route=PublicOpponentRankService.Route(region);
            if(route==null||puuid.Length==0)return "The client's server could not be identified.";
            var configured=await Get("lol-replays/v1/rofls/path");
            if(configured is {ValueKind:JsonValueKind.String}&&configured.Value.GetString() is {Length:>0} directory&&
                !string.Equals(Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar),Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
                return "Choose the League client's replay folder to watch its automatic downloads: "+directory;
            var history=await Get($"lol-match-history/v1/products/lol/{Uri.EscapeDataString(puuid)}/matches?begIndex=0&endIndex=1");
            if(history==null||!history.Value.TryGetProperty("games",out var games))return "The latest game is not available in the client yet.";
            if(games.ValueKind==JsonValueKind.Object&&!games.TryGetProperty("games",out games))return "The latest game is not available in the client yet.";
            if(games.ValueKind!=JsonValueKind.Array)return "The latest game is not available in the client yet.";
            var game=games.EnumerateArray().Where(g=>PerformanceParser.Number(g,"gameDuration")>0).FirstOrDefault();
            if(game.ValueKind!=JsonValueKind.Object||!game.TryGetProperty("gameId",out var idValue)||!idValue.TryGetInt64(out long id)||id<=0)return "Waiting for a completed game.";
            string platform=route.Value.Platform.ToUpperInvariant(),matchId=platform+"_"+id;
            string reported=PerformanceParser.Text(game,"platformId");
            if(reported.Length==0)reported=PerformanceParser.Text(history.Value,"platformId");
            if(reported.Length==0)return "The client did not identify the latest game server; no download was started.";
            if(reported.Length>0&&!reported.Equals(platform,StringComparison.OrdinalIgnoreCase))return "The latest game belongs to another server.";
            if(ReplayMapFiles.Find(folder,matchId)!=null)return "The latest replay is already in the watched folder.";
            if(attempts.TryGetValue(matchId,out var last)&&DateTimeOffset.UtcNow-last<TimeSpan.FromMinutes(10))return "Replay download requested; waiting for the client to finish.";
            var metadata=await Get($"lol-replays/v1/metadata/{id}");
            string state=metadata==null?"":PerformanceParser.Text(metadata.Value,"state");
            if(state is "watch" or "downloading" or "checking")return "The client is preparing or downloading the replay.";
            if(state!="download")return UnavailableMessage(state);
            var checkedMe=await Get("lol-summoner/v1/current-summoner");var checkedLocale=await Get("riotclient/region-locale");var checkedPhase=await Get("lol-gameflow/v1/gameflow-phase");
            if(checkedMe==null||checkedLocale==null||checkedPhase==null||!Idle(checkedPhase.Value)||
                PerformanceParser.Text(checkedMe.Value,"puuid")!=puuid||PerformanceParser.Text(checkedLocale.Value,"region")!=region)
                return "Client state changed; auto-download will check again later.";
            var result=await request("POST",$"lol-replays/v1/rofls/{id}/download","{\"componentType\":\"replay-button_match-history\"}",token).ConfigureAwait(false);
            if(result.Length==0||!int.TryParse(result[0],out int status)||status<200||status>=300)return "The League client could not start the replay download.";
            if(attempts.Count>100)attempts.Clear();attempts[matchId]=DateTimeOffset.UtcNow;
            return "Replay download requested; it will appear when the client finishes.";
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Net.Http.HttpRequestException)
        {return "Auto-download is unavailable; downloaded ROFL files can still be opened.";}
    }
    internal static string UnavailableMessage(string state)=>state.ToLowerInvariant() switch
    {
        "incompatible" or "expired"=>"The client reports this replay as expired or incompatible. Try a game from the current League patch.",
        "missing" or "unavailable"=>"The client does not currently offer this replay. Check its download button in the client's match history; this app will retry automatically.",
        "error" or "failed"=>"The client reported a replay download error. Check its match history; this app will retry automatically.",
        _=>"The client has not confirmed replay availability. Check the latest game in its match history; downloaded ROFL files still work."
    };
}
