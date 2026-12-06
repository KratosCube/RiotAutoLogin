using System;
using System.Linq;
using RiotAutoLogin.Services;

namespace RiotAutoLogin.Models;

internal enum ReplayEventTrack { YourDeaths, BlueDeaths, RedDeaths, UnknownDeaths, Monsters, Buildings }
internal sealed record ReplayTimelineEvent(double Time,ReplayEventTrack Track,int Team,string Title,string Icon,ReviewEvent? Original)
{
    internal int Priority=>Track==ReplayEventTrack.YourDeaths?3:Original?.Kind=="TURRET_PLATE_DESTROYED"?0:Track is ReplayEventTrack.Monsters or ReplayEventTrack.Buildings?2:1;
}
internal static class ReplayTimelineEvents
{
    // Account perspective is explicit. Inspecting another champion must not turn
    // that champion's deaths into "your deaths"; neutral replays have no owner.
    internal static ReplayTimelineEvent[] Build(PerformanceMatch? match,PerformanceTimeline? timeline,ReplayMapReader.Match? replay=null)
    {
        var sourceEvents = RiotEvents(match, timeline);
        if (replay == null) return sourceEvents;
        var owner = match?.Players.FirstOrDefault(p => p.Id == match.OwnId && match.OwnId > 0);
        var localDeaths = ReplayMapActivity.ReplayDeaths(replay, timeline).Select(e =>
        {
            var victim = replay.Players[e.Player];
            bool own = owner != null && owner.Team == victim.Team &&
                ReplayMapReader.NameKey(owner.Champion) == ReplayMapReader.NameKey(victim.Champion);
            var track = own ? ReplayEventTrack.YourDeaths :
                victim.Team == 100 ? ReplayEventTrack.BlueDeaths : ReplayEventTrack.RedDeaths;
            string killer = e.Killer is int i ? replay.Players[i].Champion : "Unknown player";
            return new ReplayTimelineEvent(e.Time, track, victim.Team,
                (own ? "You · " : "") + victim.Champion + " died · " + killer + " · Replay (experimental)", "CHAMPION_KILL", null);
        });
        return sourceEvents.Concat(localDeaths).OrderBy(e => e.Time).ToArray();
    }

    private static ReplayTimelineEvent[] RiotEvents(PerformanceMatch? match,PerformanceTimeline? timeline)
    {
        if(match==null||timeline==null)return Array.Empty<ReplayTimelineEvent>();
        string Name(int id)=>match.Players.FirstOrDefault(p=>p.Id==id)?.Champion??(id==0?"Environment":"Unknown player");
        return timeline.Plays.Where(e=>e.Kind is "CHAMPION_KILL" or "ELITE_MONSTER_KILL" or "BUILDING_KILL" or "TURRET_PLATE_DESTROYED").Select(e=>
        {
            double at=e.TimestampMs.HasValue?e.TimestampMs.Value/1000d:e.Seconds;
            if(e.Kind=="CHAMPION_KILL")
            {
                var victim=match.Players.FirstOrDefault(p=>p.Id==e.Victim);
                var track=match.OwnId>0&&victim?.Id==match.OwnId?ReplayEventTrack.YourDeaths:victim?.Team==100?ReplayEventTrack.BlueDeaths:victim?.Team==200?ReplayEventTrack.RedDeaths:ReplayEventTrack.UnknownDeaths;
                return new ReplayTimelineEvent(at,track,victim?.Team??0,(track==ReplayEventTrack.YourDeaths?"You · ":"")+Name(e.Victim)+" died · killed by "+Name(e.Actor),"CHAMPION_KILL",e);
            }
            bool monster=e.Kind=="ELITE_MONSTER_KILL";
            string name=monster?Monster(e.Detail??""):e.Kind=="TURRET_PLATE_DESTROYED"?"Turret plate":(e.BuildingType+e.Detail).Contains("INHIBITOR",StringComparison.OrdinalIgnoreCase)?"Inhibitor":"Turret";
            if(!monster){string lane=(e.Detail??"").StartsWith("TOP",StringComparison.Ordinal)?"Top ":(e.Detail??"").StartsWith("MID",StringComparison.Ordinal)?"Mid ":(e.Detail??"").StartsWith("BOT",StringComparison.Ordinal)?"Bot ":"";name=lane+name;}
            string actor=e.Actor>0?Name(e.Actor):e.Team==100?"Blue team":e.Team==200?"Red team":"Unknown team";
            return new ReplayTimelineEvent(at,monster?ReplayEventTrack.Monsters:ReplayEventTrack.Buildings,e.Team,name+" · "+actor,e.Kind+" "+e.Detail+" "+e.BuildingType,e);
        }).Where(e=>double.IsFinite(e.Time)&&e.Time>=0).OrderBy(e=>e.Time).ToArray();
    }
    private static string Monster(string detail)
    {
        if(detail.Contains("DRAGON",StringComparison.OrdinalIgnoreCase))
        {
            foreach(var pair in new[]{("ELDER","Elder Dragon"),("INFERNAL","Infernal Dragon"),("FIRE","Infernal Dragon"),("AIR","Cloud Dragon"),("CLOUD","Cloud Dragon"),("EARTH","Mountain Dragon"),("MOUNTAIN","Mountain Dragon"),("WATER","Ocean Dragon"),("OCEAN","Ocean Dragon"),("HEXTECH","Hextech Dragon"),("CHEMTECH","Chemtech Dragon")})
                if(detail.Contains(pair.Item1,StringComparison.OrdinalIgnoreCase))return pair.Item2;
            return "Dragon";
        }
        return detail.Contains("BARON",StringComparison.OrdinalIgnoreCase)?"Baron Nashor":detail.Contains("RIFTHERALD",StringComparison.OrdinalIgnoreCase)?"Rift Herald":detail.Contains("HORDE",StringComparison.OrdinalIgnoreCase)?"Void grubs":detail.Contains("ATAKHAN",StringComparison.OrdinalIgnoreCase)?"Atakhan":"Epic monster";
    }
}
