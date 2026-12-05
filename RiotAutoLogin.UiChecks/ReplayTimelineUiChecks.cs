using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using Point=System.Windows.Point;

internal static class ReplayTimelineUiChecks
{
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
    internal static void Run()
    {
        var match=ReplayMapFixture.Match();match.Seconds=1800;
        var data=new PerformanceTimeline{DetailVersion=2,MapDetailVersion=1};
        for(int i=0;i<80;i++)data.Plays.Add(new(){Kind="CHAMPION_KILL",Victim=i%10+1,Actor=(i+5)%10+1,TimestampMs=100000+i*20000});
        for(int i=0;i<30;i++)data.Plays.Add(new(){Kind="ELITE_MONSTER_KILL",Actor=2,Team=i%2==0?100:200,Seconds=120+i*50,Detail=i%2==0?"DRAGON INFERNAL_DRAGON":"BARON_NASHOR"});
        for(int i=0;i<20;i++)data.Plays.Add(new(){Kind="BUILDING_KILL",Actor=2,Team=100,Seconds=200+i*50,BuildingType="TOWER_BUILDING",Detail="TOP_LANE TOWER_BUILDING"});
        // A simultaneous fight remains fully accessible at narrow widths.
        for(int i=0;i<8;i++)data.Plays.Add(new(){Kind="CHAMPION_KILL",Actor=6,Victim=1,TimestampMs=905000});
        var view=new ReplayEventTimeline();view.SetContext(match,data,1800);
        var host=new Window{Content=view,Width=1000,Height=260,Background=(System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("MainBackgroundBrush")};
        try
        {
            host.Show();
            foreach(double width in new[]{1000d,400d})
            {
                host.Width=width;host.UpdateLayout();Render(view);
                Check(view.DisplayedEventCount==data.Plays.Count,"Every death/objective remains in a rendered cluster at wide and compact sizes.");
                var bounds=view.HitBounds;
                for(int i=0;i<bounds.Length;i++)for(int j=i+1;j<bounds.Length;j++)Check(!bounds[i].IntersectsWith(bounds[j]),"Adjacent event groups must have disjoint hit targets so every group is reachable.");
                int builds=view.SceneBuildCount;view.CursorSeconds=700;Render(view);view.CursorSeconds=100;Render(view);
                Check(view.SceneBuildCount==builds,"Playback/rewind must reuse the static event scene.");
                var cluster=view.HitBounds.First();double chosen=-1;view.TimeSelected+=t=>chosen=t;
                Check(view.ChooseAt(new Point(cluster.X+cluster.Width/2,cluster.Y+cluster.Height/2))&&chosen>=0,"Clicking a visual marker must seek to its recorded timestamp.");
            }
            host.Width=1000;host.UpdateLayout();Render(view);
            var grouped=view.HitBounds.First(b=>
            {
                view.ChooseAt(new Point(b.X+b.Width/2,b.Y+b.Height/2));for(int i=0;i<12;i++){view.ChooseAt(new Point(b.X+b.Width/2,b.Y+b.Height/2));if(view.SelectedEvent?.Time==905)return true;}return false;
            });
            var all=new HashSet<ReviewEvent>();for(int i=0;i<12;i++){view.ChooseAt(new Point(grouped.X+grouped.Width/2,grouped.Y+grouped.Height/2));if(view.SelectedEvent?.Time==905)all.Add(view.SelectedEvent.Original);}
            Check(all.Count==8,"A dense simultaneous group cycles through all original events without losing deaths.");
            view.CursorSeconds=900;Render(view);AccountGridChecks.Capture(host,"replay-map-event-timeline-preview.png");
            view.SetContext(null,null,1);Render(view);Check(view.DisplayedEventCount==0&&!view.Entries.Any(),"Changing to an unavailable timeline clears old event identities.");
        }
        finally{host.Close();}
        Console.WriteLine("Replay timeline native UI: every clustered event, click seeking, simultaneous-event cycling, compact/wide scenes and cached playback cursor passed.");
    }
    private static void Render(FrameworkElement element)
    {
        element.InvalidateVisual();element.UpdateLayout();element.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Render);
        new RenderTargetBitmap(Math.Max(1,(int)element.ActualWidth),Math.Max(1,(int)element.ActualHeight),96,96,PixelFormats.Pbgra32).Render(element);
    }
}
