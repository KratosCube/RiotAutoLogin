using RiotAutoLogin.Models;

internal static class ReplayTimelineChecks
{
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
    internal static void Run()
    {
        var match=ReplayMapFixture.Match();match.OwnId=6;
        var timeline=new PerformanceTimeline{Plays=new()
        {
            new(){Kind="CHAMPION_KILL",Victim=6,Actor=1,TimestampMs=91234},
            new(){Kind="CHAMPION_KILL",Victim=1,Actor=6,Seconds=120},
            new(){Kind="CHAMPION_KILL",Victim=7,Actor=1,Seconds=121},
            new(){Kind="CHAMPION_KILL",Victim=99,Actor=0,Seconds=122},
            new(){Kind="ELITE_MONSTER_KILL",Team=100,Actor=1,Seconds=125,Detail="DRAGON INFERNAL_DRAGON"},
            new(){Kind="BUILDING_KILL",Team=200,BuildingTeam=100,Actor=6,Seconds=130,BuildingType="TOWER_BUILDING",Detail="TOP_LANE TOWER_BUILDING"},
            new(){Kind="TURRET_PLATE_DESTROYED",Team=200,Actor=6,Seconds=90},
            new(){Kind="WARD_PLACED",Actor=1,Seconds=80},
            new(){Kind="CHAMPION_KILL",Victim=1,TimestampMs=-1}
        }};
        var events=ReplayTimelineEvents.Build(match,timeline);
        Check(events.Length==7&&events.Zip(events.Skip(1),(a,b)=>a.Time<=b.Time).All(b=>b),"Relevant recorded events are chronological, with no vision noise or invalid negative timestamps.");
        Check(events.Single(e=>e.Track==ReplayEventTrack.YourDeaths) is {Time:91.234,Team:200},"Your deaths use the account's real participant ID and exact milliseconds, colored by victim team.");
        Check(events.Single(e=>e.Track==ReplayEventTrack.BlueDeaths).Original.Victim==1&&events.Single(e=>e.Track==ReplayEventTrack.RedDeaths).Original.Victim==7,"All other victims retain their own teams, independent of the killer team.");
        Check(events.Single(e=>e.Track==ReplayEventTrack.UnknownDeaths).Title.Contains("Environment"),"Unknown victims/executions remain visible without borrowing a champion identity.");
        Check(events.Any(e=>e.Track==ReplayEventTrack.Monsters&&e.Title.Contains("Dragon"))&&events.Count(e=>e.Track==ReplayEventTrack.Buildings)==2,"Epic monsters, structures and plate events remain available in their objective tracks.");
        match.OwnId=0;Check(!ReplayTimelineEvents.Build(match,timeline).Any(e=>e.Track==ReplayEventTrack.YourDeaths),"A neutral replay must never guess whose deaths are yours.");
        match.OwnId=1;Check(ReplayTimelineEvents.Build(match,timeline).Single(e=>e.Track==ReplayEventTrack.YourDeaths).Original.Victim==1,"Another account perspective for the same match is classified independently.");
        Check(ReplayTimelineEvents.Build(match,null).Length==0,"Unavailable event data is not invented.");
        Console.WriteLine("Replay visual timeline: account perspective, victim teams, exact timestamps, unknown deaths, objective categories and missing data passed.");
    }
}
