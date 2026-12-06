using System;
using System.Collections.Generic;
using System.Linq;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

// Moment markers, not an alive/dead simulation. No guessed death timer or recall.
internal sealed record ReplayActivity(int Player,double Time,ReplayMapReader.Position Point,string Kind,string Description,bool Uncertain);
internal static class ReplayMapActivity
{
    internal static ReplayActivity[] Build(ReplayMapReader.Match data,PerformanceMatch? match,PerformanceTimeline? timeline)
    {
        var result=new List<ReplayActivity>();
        if(match!=null&&timeline!=null)
        foreach(var e in timeline.Plays.Where(e=>e.Kind=="CHAMPION_KILL"))
        {
            var victim=match.Players.FirstOrDefault(p=>p.Id==e.Victim);if(victim==null)continue;
            int i=Array.FindIndex(data.Players,p=>p.Team==victim.Team&&ReplayMapReader.NameKey(p.Champion)==ReplayMapReader.NameKey(victim.Champion));
            if(i<0)continue;double at=e.TimestampMs.HasValue?e.TimestampMs.Value/1000d:e.Seconds;
            var point=e.PositionX.HasValue&&e.PositionZ.HasValue?new ReplayMapReader.Position(e.PositionX.Value,e.PositionZ.Value):(ReplayMapReader.Position?)null;
            bool uncertain=point is not {} q||!q.Valid;
            if(uncertain)point=ReplayMapReader.At(data.Players[i],at)?.Point;
            if(point is {} p&&p.Valid&&double.IsFinite(at)&&at>=0&&at<=data.Duration)
                result.Add(new(i,at,p,"Death","Death recorded · Riot events. Respawn time is not known.",uncertain));
        }
        for(int i=0;i<data.Players.Length;i++)
        {
            var samples=data.Players[i].Samples;
            for(int j=1;j<samples.Count;j++)
            {
                var a=samples[j-1];var b=samples[j];double dt=b.Time-a.Time;
                // Only flag abrupt observation corrections. Never interpolate a
                // cause from a long gap, distance alone or a stationary champion.
                if(dt<=0||dt>15||a.Point.Distance(b.Point)<Math.Max(2500,dt*1000))continue;
                bool baseArrival=b.Point.Distance(data.Players[i].Team==100?new(400,400):new(14400,14400))<1800;
                result.Add(new(i,b.Time,b.Point,"Jump",baseArrival?"Base arrival · cause unconfirmed (recall, respawn or another correction).":"Position jump · cause unconfirmed.",true));
            }
        }
        foreach (var e in ReplayDeaths(data, timeline))
        {
            var location = ReplayMapReader.At(data.Players[e.Player], e.Time);
            if (location is not { } position || !position.Point.Valid) continue;
            string killer = e.Killer is int i ? data.Players[i].Champion : "Unknown player";
            result.Add(new(e.Player, e.Time, position.Point, "Death",
                "Death · " + killer + " · Replay (experimental)", position.Evidence != ReplayEvidence.Recorded));
        }
        foreach(var e in data.ChampionStates.Where(e=>e.Evidence==ReplayEvidence.Recorded&&
            e.Kind!=ReplayChampionStatusKind.Death&&e.Player>=0&&e.Player<data.Players.Length))
        {
            var point=ReplayMapReader.At(data.Players[e.Player],e.Time)?.Point;
            if(point.HasValue)result.Add(new(e.Player,e.Time,point.Value,e.Kind.ToString(),e.Kind+" recorded · replay",false));
        }
        return result.DistinctBy(e=>(e.Player,e.Time,e.Kind)).OrderBy(e=>e.Time).ToArray();
    }
    internal static IEnumerable<ReplayChampionStatus> ReplayDeaths(ReplayMapReader.Match? data, PerformanceTimeline? timeline)
    {
        // Prefer the Riot timeline's event clock and coordinates when present.
        // Mixing both clocks can render the same death twice.
        if (data == null || timeline?.Plays.Any(e => e.Kind == "CHAMPION_KILL") == true)
            return Array.Empty<ReplayChampionStatus>();

        return data.ChampionStates.Where(e => e.Kind == ReplayChampionStatusKind.Death &&
            e.Source == ReplaySource.Rofl && e.Evidence is (ReplayEvidence.Corroborated or ReplayEvidence.Recorded) &&
            e.Player >= 0 && e.Player < data.Players.Length);
    }
    internal static IEnumerable<ReplayActivity> Recent(ReplayActivity[] entries,double time)
    {
        int lo=0,hi=entries.Length;
        while(lo<hi){int mid=(lo+hi)/2;if(entries[mid].Time<time-8)lo=mid+1;else hi=mid;}
        for(int i=lo;i<entries.Length&&entries[i].Time<=time;i++)yield return entries[i];
    }
}
