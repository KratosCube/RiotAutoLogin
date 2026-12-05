using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal sealed class ReplayLibrarySettings
{
    public string Folder { get; set; }=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"League of Legends","Replays");
    public bool Watch { get; set; }=true;
    public bool AutoDownload { get; set; }
    internal static string SettingsPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),BuildChannel.DataDirectoryName,"replay-library.json");
    internal static ReplayLibrarySettings Load(string? path=null)
    {
        try{return JsonSerializer.Deserialize<ReplayLibrarySettings>(File.ReadAllText(path??SettingsPath))??new();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return new();}
    }
    internal void Save(string? path=null)
    {
        path??=SettingsPath;Directory.CreateDirectory(Path.GetDirectoryName(path)!);string temp=path+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(this));File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
internal sealed record ReplayLibraryEntry(string Path,long Length,long Stamp,PerformanceMatch? Replay,string Problem,bool Pending=false)
{
    public string File=>System.IO.Path.GetFileName(Path);
    public string Duration=>Replay?.DurationLabel??"—";
    public string Champions=>Replay==null?"":string.Join(" · ",Replay.Players.Select(p=>p.Champion));
    public string Availability=>Replay==null?Problem:"Ready";
    public bool Ready=>Replay!=null;
}
// Header/footer indexing only. Does not copy, decode or upload ROFLs and never
// makes API requests while scanning a directory.
internal sealed class ReplayLibrary
{
    private readonly Dictionary<string,ReplayLibraryEntry> cache=new(StringComparer.OrdinalIgnoreCase);
    internal ReplayLibraryEntry[] Scan(string folder,CancellationToken token)
    {
        if(!Directory.Exists(folder)){cache.Clear();return Array.Empty<ReplayLibraryEntry>();}
        var files=new DirectoryInfo(folder).EnumerateFiles("*",SearchOption.TopDirectoryOnly).Where(f=>f.Extension.Equals(".rofl",StringComparison.OrdinalIgnoreCase)).OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
        var result=new List<ReplayLibraryEntry>();var retained=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in files)
        {
            token.ThrowIfCancellationRequested();string path=file.FullName;retained.Add(path);
            long length=file.Length,stamp=file.LastWriteTimeUtc.Ticks;
            if(cache.TryGetValue(path,out var saved)&&saved.Length==length&&saved.Stamp==stamp&&!saved.Pending){result.Add(saved);continue;}
            PerformanceMatch? replay=null;string problem="";bool pending=false;
            try{replay=ReplayMapReader.Inspect(path,token);}
            catch(InvalidDataException ex){pending=length<275||ex.Message.Contains("Invalid replay metadata")||ex.Message.Contains("incomplete");problem=pending?"Downloading or incomplete":ex.Message;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException){pending=true;problem="Downloading or unavailable";}
            var entry=new ReplayLibraryEntry(path,length,stamp,replay,problem,pending);cache[path]=entry;result.Add(entry);
        }
        foreach(string old in cache.Keys.Where(p=>!retained.Contains(p)).ToArray())cache.Remove(old);
        return result.ToArray();
    }
}
