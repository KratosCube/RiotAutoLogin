using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

internal static class ReplayMapChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    internal static async Task Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"replay-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            var match=ReplayMapFixture.Match();string file=Path.Combine(dir,"EUN1-123.rofl");ReplayMapFixture.Write(file);
            Check(ReplayMapFiles.Find(dir,"EUN1_123")==file,"EUNE replay discovery must accept Riot's hyphenated names.");
            var d=ReplayMapReader.Read(file,match,default);
            Check(d.Players.Length==10&&d.Players.All(p=>ReplayMapReader.At(p,0)!=null),"All ten opening keyframe positions must be visible at 00:00.");
            Check(d.Players[0].Samples.Count==2&&d.Players[0].Samples[1].Path.Length==2&&d.Players[0].Samples[1].Point==new ReplayMapReader.Position(5000,7000),"Decode packet-96 waypoint plan from the transport.");
            Check(d.Wards.Count==1&&d.Wards[0].Owner==0&&d.Wards[0].Type=="Trinket ward"&&d.Wards[0].Start==10&&d.Wards[0].End==60&&d.Wards[0].Point==new ReplayMapReader.Position(5000,7000),"Decode exact ward join, owner, type, coordinates and lifetime.");
            Check(d.Camps.Count==1&&d.Camps[0].Start==50&&d.Camps[0].End==350,"Observed camp respawn interval must survive decode.");
            Check(d.Objectives.Count==0&&d.ChampionStates.Count==0,"Unsupported lifecycles must not be fabricated.");
            string zipped=Path.Combine(dir,"compressed.rofl");ReplayMapFixture.Write(zipped,true);
            Check(ReplayMapReader.Read(zipped,match,default).Wards[0].Point==d.Wards[0].Point,"Zstd and uncompressed transports must decode the same coordinates.");
            var p=new ReplayMapReader.Player("Ahri",100);p.Samples.Add(new(0,new[]{new ReplayMapReader.Position(1000,1000),new ReplayMapReader.Position(1400,1000)},400));p.Samples.Add(new(1,new[]{new ReplayMapReader.Position(1400,1000)},0));
            Check(ReplayMapReader.At(p,.5) is {Evidence:ReplayEvidence.Interpolated,Point.X:1200},"Interpolate a matching waypoint path.");
            Check(ReplayMapReader.At(p,200) is {Evidence:ReplayEvidence.LastKnown,Point.X:1400},"Stationary champions retain their last position.");
            p.Samples.Add(new(2,new[]{new ReplayMapReader.Position(14000,14000)},0));
            Check(ReplayMapReader.At(p,1.9)?.Point.X==1400&&ReplayMapReader.At(p,2)?.Point.X==14000,"Large corrections snap rather than crossing the map.");
            p.Samples.RemoveAt(2);p.Samples.RemoveAt(1);
            Check(ReplayMapReader.At(p,15) is {Evidence:ReplayEvidence.Projected,Point.X:1400},"Opening path projection holds its endpoint and stays uncertain.");
            p.Samples.Clear();p.Samples.Add(new(20,new[]{new ReplayMapReader.Position(1000,1000)},0));Check(ReplayMapReader.At(p,0)==null,"Do not backfill a future observation.");
            var corner=ReplayMapProjection.Normalize(-120,-120);var top=ReplayMapProjection.Normalize(14870,14980);
            Check(corner==(0d,1d)&&top==(1d,0d),"Map bounds and inverted Z must align.");
            string cache=Path.Combine(dir,"cache");var first=await ReplayMapCache.LoadAsync(file,match,default,cache);
            string saved=Directory.GetFiles(cache).Single();var stamp=File.GetLastWriteTimeUtc(saved);
            var second=await ReplayMapCache.LoadAsync(file,match,default,cache);
            Check(second.Wards.Count==first.Wards.Count&&second.Players[0].Samples.Count==2&&File.GetLastWriteTimeUtc(saved)==stamp,"Reuse decoded disk cache without rewriting it.");
            match.Players[1].Champion="Lee Sin";
            Check((await ReplayMapCache.LoadAsync(file,match,default,cache)).Players.Length==10&&Directory.GetFiles(cache).Length==1&&File.GetLastWriteTimeUtc(saved)==stamp,"Client/API champion-name variants must reuse the same validated cache.");
            match.Players[1].Champion="LeeSin";
            File.WriteAllText(saved,"broken cache");Check((await ReplayMapCache.LoadAsync(file,match,default,cache)).Wards.Count==1,"Corrupt cache must recover by decoding the source.");
            var metadata=ReplayMapReader.Inspect(file,default);
            Check(metadata.Id=="EUN1_123"&&metadata.Players.Count==10&&metadata.OwnId==0&&metadata.Map==null&&metadata.Started==0,"A local replay must get its own roster/identity without inventing account, map or date metadata.");
            var savedGame=new ReplaySavedGame(match,new PerformanceTimeline());
            Check(ReferenceEquals(ReplayMapSource.FindSaved(metadata,new[]{savedGame}),savedGame),"An exact identity/roster/duration match can reuse its saved timeline.");
            string wrong=Path.Combine(dir,"NA1_999.rofl");File.Copy(file,wrong);
            var other=ReplayMapReader.Inspect(wrong,default);
            Check(other.Id=="NA1_999"&&ReplayMapReader.Read(wrong,other,default).Players.Length==10,"Another supported replay must decode using its own metadata.");
            Check(ReplayMapSource.FindSaved(other,new[]{savedGame})==null,"Selecting another replay must not attach the previously selected game's events.");
            string renamed=Path.Combine(dir,"renamed.rofl");File.Copy(file,renamed);var unknown=ReplayMapReader.Inspect(renamed,default);
            Check(unknown.Id==""&&ReplayMapReader.Read(renamed,unknown,default).Players.Length==10&&ReplayMapSource.FindSaved(unknown,new[]{savedGame})==null,"A renamed replay remains viewable locally without guessing a match ID or attaching API data.");
            metadata.Players[0].Champion="Different";Check(ReplayMapSource.FindSaved(metadata,new[]{savedGame})==null,"Filename alone is insufficient to attach a saved timeline.");

            Reject(()=>ReplayMapReader.Read(wrong,match,default),"All platforms need match identity guards.");
            Check(Reject(()=>ReplayMapReader.Read(wrong,match,default),"Wrong-game replay rejected.").Message.Contains("EUN1-123.rofl"),"A mismatch must show the expected replay filename.");
            string versionFile=Path.Combine(dir,"unsupported.rofl");var differentBuild=File.ReadAllBytes(file);differentBuild[15]=(byte)'9';File.WriteAllBytes(versionFile,differentBuild);
            string versionMessage=Reject(()=>ReplayMapReader.Read(versionFile,match,default),"Unknown build rejected.").Message;
            Check(versionMessage.Contains("96.23.841.8428")&&versionMessage.Contains(ReplayMapReader.Build),"Compatibility errors must identify both actual and supported builds.");
            var unsupported=File.ReadAllBytes(file);unsupported[6]^=1;File.WriteAllBytes(wrong,unsupported);Reject(()=>ReplayMapReader.Read(wrong,match,default),"Reject unknown fingerprints.");
            File.WriteAllBytes(wrong,File.ReadAllBytes(file)[..100]);Reject(()=>ReplayMapReader.Read(wrong,match,default),"Reject truncated replay.");
            using var cancellation=new CancellationTokenSource();cancellation.Cancel();
            try{await ReplayMapCache.LoadAsync(file,match,cancellation.Token,cache);throw new Exception("Cancellation ignored.");}catch(OperationCanceledException){}
            Console.WriteLine("Replay map: synthetic ROFL2/Zstd, positions, ward/camp joins, projection, identity, cache and cancellation passed.");
        }
        finally{Directory.Delete(dir,true);}
    }
    private static Exception Reject(Action action,string message){try{action();}catch(Exception ex) when(ex is IOException or InvalidDataException){return ex;}throw new Exception(message);}
}
