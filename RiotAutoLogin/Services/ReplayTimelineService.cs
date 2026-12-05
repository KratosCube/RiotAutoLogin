using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal sealed record ReplayTimelineResult(ReplaySavedGame? Game,string Message);
internal sealed class ReplayTimelineService(Func<string,string,CancellationToken,Task<JsonElement?>> get,Func<string> readKey,string directory)
{
    private readonly SemaphoreSlim gate=new(1,1);
    internal async Task<ReplayTimelineResult> ReadAsync(PerformanceMatch replay,CancellationToken token)
    {
        if(!ReplayMapFiles.HasMatchName(replay.Id))return new(null,"Riot events need the original replay filename.");
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string path=Path.Combine(directory,replay.Id.ToUpperInvariant()+"-map-v1.json");
            try
            {
                if(File.Exists(path)&&new FileInfo(path).Length<32L*1024*1024)
                {
                    var saved=JsonSerializer.Deserialize<ReplaySavedGame>(await File.ReadAllTextAsync(path,token).ConfigureAwait(false));
                    if(saved?.Timeline?.MapDetailVersion>=1&&ReplayMapSource.FindSaved(replay,new[]{saved})!=null)
                        return new(saved,"Riot events · saved locally");
                }
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or NullReferenceException) { }
            string key=readKey();
            if(string.IsNullOrWhiteSpace(key))return new(null,"Add a Riot API key in Settings to load events automatically. Replay playback works offline.");
            string platform=replay.Id.Split('_')[0];
            var route=PublicOpponentRankService.Route(platform);
            if(route==null)return new(null,"Riot events are unavailable for this server. Local replay playback is available.");
            string url=$"https://{route.Value.Cluster}.api.riotgames.com/lol/match/v5/matches/{Uri.EscapeDataString(replay.Id)}";
            var detail=await get(url,key,token).ConfigureAwait(false);
            if(detail==null)return new(null,"Riot match details are unavailable. Local replay playback is available.");
            var match=PerformanceParser.Match(detail.Value,replay.Id,null);
            if(match.Map!=11||ReplayMapSource.FindSaved(replay,new[]{new ReplaySavedGame(match,null)})==null)
                return new(null,"Riot data does not match this replay and was not attached.");
            var json=await get(url+"/timeline",key,token).ConfigureAwait(false);
            if(json==null)return new(null,"Riot timeline is not available yet. Local replay playback is available.");
            var timeline=PerformanceParser.Timeline(json.Value,match);
            var result=new ReplaySavedGame(match,timeline);
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.CreateDirectory(directory);string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(result),token).ConfigureAwait(false);File.Move(temp,path,true);}
                finally{if(File.Exists(temp))File.Delete(temp);}
                foreach(var old in new DirectoryInfo(directory).EnumerateFiles("*-map-v1.json").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(64))old.Delete();
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            return new(result,"Riot events loaded");
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is System.Net.Http.HttpRequestException or JsonException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
        {return new(null,ex is RiotApiException?ex.Message:"Riot events are unavailable. Check your API key and network; replay playback is available.");}
        finally{gate.Release();}
    }
}
