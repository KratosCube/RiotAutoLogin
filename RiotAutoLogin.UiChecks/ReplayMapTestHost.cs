using System.Windows;
using System.Windows.Controls;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

// Test-only window host. Production embeds the same control in Analytics.
internal sealed class ReplayMapTestHost : Window
{
    internal ReplayMapView View {get;}
    internal ReplayMapTestHost(PerformanceMatch? match,PerformanceTimeline? timeline,bool discoverReplay=true,string? replayCacheDirectory=null,
        IEnumerable<ReplaySavedGame>? savedGames=null,Func<PerformanceMatch,CancellationToken,Task<ReplayTimelineResult>>? events=null)
    {
        Title="Replay map";Width=1050;Height=830;MinWidth=740;MinHeight=590;
        View=new(match,timeline,discoverReplay,replayCacheDirectory,savedGames,events);Content=View;
        Closed+=(_,_)=>View.Dispose();
    }
    internal ReplayMapView.MapSurface Surface=>View.Surface;
    internal Slider TimeSlider=>View.TimeSlider;
    internal string LoadFeedbackText=>View.LoadFeedbackText;
    internal bool LoadFeedbackVisible=>View.LoadFeedbackVisible;
    internal PerformanceMatch? CurrentReplay=>View.CurrentReplay;
    internal PerformanceTimeline? CurrentTimeline=>View.CurrentTimeline;
    internal void SetPreviewData(ReplayMapReader.Match data)=>View.SetPreviewData(data);
    internal Task<bool> OpenReplayAsync(string path,bool loadAssets=true)=>View.OpenReplayAsync(path,loadAssets);
}
