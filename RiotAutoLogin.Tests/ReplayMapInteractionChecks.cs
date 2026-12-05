using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

internal static class ReplayMapInteractionChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    internal static void Run()
    {
        var match=ReplayMapFixture.Match();
        var data=new ReplayMapReader.Match{Duration=120,Players=match.Players.Select(p=>new ReplayMapReader.Player(p.Champion,p.Team)
            {Samples=new(){new(0,new[]{new ReplayMapReader.Position(6000,6000)},0),new(60,new[]{new ReplayMapReader.Position(6000,6000)},0)}}).ToArray()};
        // Participant IDs are API identities, not ROFL array offsets.
        match.Players[0].Id=42;
        var timeline=new PerformanceTimeline{Plays=new(){new(){Kind="CHAMPION_KILL",Victim=42,TimestampMs=30500,Seconds=30,PositionX=6100,PositionZ=6200}}};
        var entries=ReplayMapActivity.Build(data,match,timeline);
        Check(entries.Single() is {Player:0,Time:30.5,Kind:"Death",Uncertain:false},"Map death events by team/champion, retaining exact milliseconds and recorded position.");
        Check(!ReplayMapActivity.Recent(entries,30).Any()&&ReplayMapActivity.Recent(entries,31).Any()&&!ReplayMapActivity.Recent(entries,39).Any()&&ReplayMapActivity.Recent(entries,31).Any(),"Seeking backwards restores moment markers without a mutable lifecycle.");
        Check(ReplayMapActivity.Build(data,null,null).Length==0,"Stationary or missing observations must not invent death or recall.");
        data.Players[0].Samples.Add(new(61,new[]{new ReplayMapReader.Position(400,400)},0));
        var jumps=ReplayMapActivity.Build(data,match,timeline);
        Check(jumps.Last() is {Kind:"Jump",Uncertain:true}&&jumps.Last().Description.Contains("unconfirmed"),"A base correction is explicitly uncertain, never relabelled as a recall or respawn.");
        data.ChampionStates.Add(new(0,65,ReplayChampionStatusKind.Recall,null,ReplaySource.Rofl,ReplayEvidence.Recorded));
        Check(ReplayMapActivity.Build(data,null,null).Any(e=>e.Kind=="Recall"&&!e.Uncertain),"Future recorded recall observations have a distinct marker.");
        var drawing=new ReplayDrawing();
        Check(!drawing.Begin(new(double.NaN,.5),0)&&!drawing.Begin(new(-.1,.5),0),"Invalid/outside map positions cannot begin a stroke.");
        Check(drawing.Begin(new(.25,.5),1),"Begin a normalized map stroke.");drawing.Add(new(.75,.5));drawing.End();
        Check(drawing.Strokes.Single().Points.Last()==new ReplayInkPoint(.75,.5),"Drawing stores terrain-relative coordinates independently of size/DPI.");
        drawing.Begin(new(.1,.1),2);drawing.End();drawing.Undo();Check(drawing.Strokes.Count==1,"Undo removes just the most recent stroke.");
        drawing.Clear();Check(drawing.Strokes.Count==0,"Clear resets the session's drawings.");
        for(int i=0;i<200;i++){drawing.Begin(new(.1,.1),0);drawing.End();}Check(drawing.Strokes.Count==128,"Stroke count bounds per-frame rendering work.");
        var profile=ReplayDecoderProfiles.Resolve(ReplayMapReader.Build,Convert.FromHexString("8bbfcd5af2bc92db"));
        Check(profile.Protocol=="rift-16.23","The current build selects its exact validated protocol.");
        bool rejected=false;try{ReplayDecoderProfiles.Resolve("16.24.1.1",Convert.FromHexString(profile.Fingerprint));}catch(InvalidDataException){rejected=true;}
        Check(rejected,"An identical fingerprint alone must not automatically authorize a future patch.");
        rejected=false;try{ReplayDecoderProfiles.Resolve(profile.Build,new byte[8]);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"A familiar build with a different fingerprint must also fail closed.");
        Check(ReplayAutoDownload.UnavailableMessage("expired").Contains("patch")&&ReplayAutoDownload.UnavailableMessage("").Contains("not confirmed"),"Download status distinguishes expiry from unavailable metadata.");
        Console.WriteLine("Replay interactions: exact death identity/time, uncertain jumps, recorded status readiness, reversible markers, bounded normalized drawing and strict patch profile dispatch passed.");
    }
}
