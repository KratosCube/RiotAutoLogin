using System.Net;
using System.Text.Json;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

internal static class ReplayAutomationChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    private static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value);
    internal static async Task Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"replay-auto-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            var defaults=new ReplayLibrarySettings();Check(defaults.Watch&&!defaults.AutoDownload,"Discovery defaults on; downloading must be opt-in.");
            string settingsFile=Path.Combine(dir,"settings.json");new ReplayLibrarySettings{Folder=dir,Watch=false,AutoDownload=true}.Save(settingsFile);
            var settings=ReplayLibrarySettings.Load(settingsFile);Check(settings.Folder==dir&&!settings.Watch&&settings.AutoDownload,"Replay options persist independently of account data.");
            var library=new ReplayLibrary();string replayFile=Path.Combine(dir,"EUN1-123.rofl");File.WriteAllBytes(replayFile,new byte[50]);
            Check(library.Scan(dir,default).Single() is {Ready:false,Pending:true},"Partially downloaded replay is not opened or marked ready.");
            ReplayMapFixture.Write(replayFile);var row=library.Scan(dir,default).Single();Check(row.Ready&&row.Replay?.Id=="EUN1_123","A completed download is discovered automatically on the next scan.");
            Check(ReferenceEquals(row,library.Scan(dir,default).Single()),"Unchanged ready files reuse header metadata without decoding again.");
            var source=row.Replay!;File.Move(replayFile,Path.Combine(dir,"renamed.rofl"));Check(library.Scan(dir,default).Single().Replay?.Id=="","Renaming a file clears the inferred match identity.");
            File.Delete(Path.Combine(dir,"renamed.rofl"));Check(library.Scan(dir,default).Length==0,"Deleted replay entries disappear.");
            int requests=0;string key="test-key";bool mismatch=false;
            JsonElement Detail()=>Json(new {metadata=new {matchId=source.Id},info=new {gameCreation=1700000000000L,gameDuration=source.Seconds,queueId=420,mapId=11,gameVersion="16.23.841.8428",participants=ReplayMapFixture.Champions.Select((c,i)=>new {participantId=i+1,teamId=i<5?100:200,puuid="p"+i,championName=mismatch&&i==0?"Wrong":c,teamPosition=""})}});
            JsonElement Timeline()=>Json(new {metadata=new {matchId=source.Id},info=new {frames=new[]{new {timestamp=60000,participantFrames=new Dictionary<string,object>(),events=new[]{new {type="BUILDING_KILL",timestamp=30000,killerId=6,teamId=100,buildingType="TOWER_BUILDING",towerType="OUTER_TURRET",laneType="TOP_LANE",position=new {x=981,y=10441}}}}}}});
            Task<JsonElement?> Get(string url,string credential,CancellationToken token)
            {
                requests++;Check(url.StartsWith("https://europe.api.riotgames.com/")&&credential==key,"EUNE timeline routes through the shared European API, using only the supplied key.");
                return Task.FromResult<JsonElement?>(url.EndsWith("/timeline")?Timeline():Detail());
            }
            string cache=Path.Combine(dir,"events");var events=new ReplayTimelineService(Get,()=>key,cache);
            var result=await events.ReadAsync(source,default);
            Check(requests==2&&result.Game?.Match.OwnId==0&&result.Game.Timeline?.MapDetailVersion==1&&result.Game.Timeline.Plays.Single().BuildingTeam==100,"Automatic event loading obtains both documents, validates participants and preserves the building owner's team without inventing an own player.");
            key="";var offline=await new ReplayTimelineService(Get,()=>key,cache).ReadAsync(source,default);
            Check(offline.Game!=null&&requests==2,"Parsed events are reusable without an API key or another HTTP request.");
            var missing=await new ReplayTimelineService(Get,()=>key,Path.Combine(dir,"no-cache")).ReadAsync(source,default);
            Check(missing.Game==null&&missing.Message.Contains("Settings")&&requests==2,"No-key mode preserves local playback and makes no requests.");
            key="test-key";mismatch=true;var rejected=await new ReplayTimelineService(Get,()=>key,Path.Combine(dir,"mismatch")).ReadAsync(source,default);
            Check(rejected.Game==null&&requests==3,"Wrong roster data must not attach or trigger a timeline request.");
            var forbidden=new ReplayTimelineService((_,_,_)=>throw new RiotApiException(HttpStatusCode.Forbidden),()=>key,Path.Combine(dir,"forbidden"));
            Check((await forbidden.ReadAsync(source,default)).Game==null,"An expired key does not prevent local replay use.");
            await DownloadChecks(dir);
            Console.WriteLine("Replay automation: partial/ready/renamed/deleted files, metadata reuse, settings, automatic event loading/cache/identity checks and opt-in client download guards passed.");
        }
        finally{Directory.Delete(dir,true);}
    }
    private static async Task DownloadChecks(string dir)
    {
        int posts=0,meReads=0;bool inGame=false,switched=false,wrongServer=false;string state="download";
        Task<string[]> Request(string method,string path,string? body,CancellationToken token)
        {
            if(method=="POST"){posts++;Check(path=="lol-replays/v1/rofls/123/download"&&body!.Contains("componentType"),"Download uses the replay endpoint and never launches a replay or changes accounts.");return Task.FromResult(new[]{"204",""});}
            object value=path switch
            {
                "lol-gameflow/v1/gameflow-phase"=>inGame?"InProgress":"Lobby",
                "riotclient/region-locale"=>new {region="EUW"},
                "lol-summoner/v1/current-summoner"=>new {puuid=switched&&++meReads>1?"other":"me"},
                "lol-replays/v1/rofls/path"=>dir,
                "lol-replays/v1/metadata/123"=>new {state},
                _=>new {platformId=wrongServer?"NA1":"EUW1",games=new {games=new[]{new {gameId=123L,gameDuration=360,gameCreation=1700000000000L}}}}
            };
            return Task.FromResult(new[]{"200",JsonSerializer.Serialize(value)});
        }
        var downloader=new ReplayAutoDownload(Request);await downloader.CheckAsync(dir,default);await downloader.CheckAsync(dir,default);
        Check(posts==1,"The same completed game must not be queued repeatedly.");
        posts=0;inGame=true;await new ReplayAutoDownload(Request).CheckAsync(dir,default);Check(posts==0,"Do not download during a game.");
        inGame=false;wrongServer=true;await new ReplayAutoDownload(Request).CheckAsync(dir,default);Check(posts==0,"Do not download a game from another server.");
        wrongServer=false;switched=true;meReads=0;await new ReplayAutoDownload(Request).CheckAsync(dir,default);Check(posts==0,"Account changes before POST must stop the download.");
        switched=false;state="downloading";await new ReplayAutoDownload(Request).CheckAsync(dir,default);Check(posts==0,"Existing client downloads are not duplicated.");
    }
}
