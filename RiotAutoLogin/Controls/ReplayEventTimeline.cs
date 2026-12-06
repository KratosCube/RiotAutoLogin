using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Controls;

// Static scene is cached; playback draws only the shared clock over it. Dense
// events retain every member in a bounded cluster, with click-to-cycle details.
internal sealed class ReplayEventTimeline : FrameworkElement
{
    private ReplayTimelineEvent[] entries=Array.Empty<ReplayTimelineEvent>();
    private PerformanceMatch? context;
    private bool available;
    private DrawingGroup? scene;
    private Size sceneSize;
    private double sceneDpi;
    private readonly List<(Rect Bounds,ReplayTimelineEvent[] Events)> hits=new();
    private ReplayTimelineEvent? selected;
    private string readout="Timeline not available · complete match analysis to load recorded events.";
    private static readonly Brush Gold=new SolidColorBrush(Color.FromRgb(244,202,105)),Blue=new SolidColorBrush(Color.FromRgb(90,193,244)),Red=new SolidColorBrush(Color.FromRgb(242,125,133));
    private readonly Dictionary<string,ImageSource> icons=new();
    internal double Duration {get;private set;}=1;
    internal double CursorSeconds;
    internal Rect PlotBounds {get;private set;}
    internal ReplayTimelineEvent[] Entries=>entries;
    internal int DisplayedEventCount=>hits.Sum(h=>h.Events.Length);
    internal int SceneBuildCount {get;private set;}
    internal ReplayTimelineEvent? SelectedEvent=>selected;
    internal Rect[] HitBounds=>hits.Select(h=>h.Bounds).ToArray();
    internal event Action<double>? TimeSelected;
    internal ReplayEventTimeline()
    {
        MinWidth=260;Height=166;Focusable=true;ClipToBounds=true;
        AutomationProperties.SetName(this,"Replay timeline: your deaths, team deaths, monsters and buildings");
        AutomationProperties.SetHelpText(this,"Click to seek. Click a numbered group again to cycle its events. Left/Right moves between recorded events.");
        MouseLeftButtonDown+=(_,e)=>{if(ChooseAt(e.GetPosition(this))){Focus();e.Handled=true;}};
        MouseMove+=(_,e)=>{var p=e.GetPosition(this);var hit=hits.FirstOrDefault(h=>h.Bounds.Contains(p));ToolTip=hit.Events==null?null:string.Join("\n",hit.Events.Take(8).Select(Describe))+(hit.Events.Length>8?"\n… click to cycle all events":"");};
        KeyDown+=(_,e)=>
        {
            if(e.Key is not (Key.Left or Key.Right or Key.Home or Key.End))return;
            var times=entries.Where(p=>p.Time<=Duration).Select(p=>p.Time).Distinct().ToArray();if(times.Length==0)return;
            double next=e.Key==Key.Home?times[0]:e.Key==Key.End?times[^1]:e.Key==Key.Left?times.LastOrDefault(t=>t<CursorSeconds-.001,times[0]):times.FirstOrDefault(t=>t>CursorSeconds+.001,times[^1]);
            TimeSelected?.Invoke(next);e.Handled=true;
        };
    }
    internal void SetContext(PerformanceMatch? match,PerformanceTimeline? timeline,double duration,RiotAutoLogin.Services.ReplayMapReader.Match? replay=null)
    {
        context=match;entries=ReplayTimelineEvents.Build(match,timeline,replay);available=timeline!=null||entries.Length>0;Duration=Math.Clamp(double.IsFinite(duration)?duration:1,1,10800);
        selected=null;scene=null;hits.Clear();Height=entries.Any(e=>e.Track==ReplayEventTrack.UnknownDeaths)?188:166;
        readout=!available?"Timeline not available · complete match analysis to load events.":entries.Length==0?"No recorded deaths or objectives in this timeline.":"Select an event · numbered groups cycle through every event";
        InvalidateVisual();
    }
    internal bool ChooseAt(Point p)
    {
        var hit=hits.FirstOrDefault(h=>h.Bounds.Contains(p));
        if(hit.Events!=null)
        {
            int previous=Array.IndexOf(hit.Events,selected);selected=hit.Events[previous<0?0:(previous+1)%hit.Events.Length];
            readout=Describe(selected)+(hit.Events.Length>1?$" · {Array.IndexOf(hit.Events,selected)+1}/{hit.Events.Length} in group":"");
            TimeSelected?.Invoke(selected.Time);InvalidateVisual();return true;
        }
        if(!PlotBounds.Contains(p))return false;
        TimeSelected?.Invoke(Math.Clamp((p.X-PlotBounds.Left)/PlotBounds.Width,0,1)*Duration);return true;
    }
    private static string Describe(ReplayTimelineEvent e)=>$"{(int)e.Time/60:00}:{(int)e.Time%60:00} · {e.Title}";
    protected override void OnRender(DrawingContext dc)
    {
        if(ActualWidth<220)return;
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if(scene==null||sceneSize!=RenderSize||sceneDpi!=dpi){scene=new();sceneSize=RenderSize;sceneDpi=dpi;using(var draw=scene.Open())DrawScene(draw);SceneBuildCount++;}
        dc.DrawDrawing(scene);
        double x=PlotBounds.Left+Math.Clamp(CursorSeconds/Duration,0,1)*PlotBounds.Width;
        dc.DrawLine(new Pen(Brushes.White,1),new(x,PlotBounds.Top),new(x,PlotBounds.Bottom));
        if(selected!=null)
        {
            var h=hits.FirstOrDefault(h=>h.Events.Contains(selected));if(h.Events!=null)dc.DrawRoundedRectangle(null,new Pen(Gold,1.5),h.Bounds,4,4);
        }
        Write(dc,readout,new(2,ActualHeight-20),(Brush)FindResource("TextColorBrush"),Math.Max(1,ActualWidth-4));
        AutomationProperties.SetItemStatus(this,readout);
    }
    private void DrawScene(DrawingContext dc)
    {
        hits.Clear();var muted=(Brush)FindResource("MutedTextBrush");var grid=(Brush)FindResource("BorderBrush");
        var rows=Enum.GetValues<ReplayEventTrack>().Where(r=>r!=ReplayEventTrack.UnknownDeaths||entries.Any(e=>e.Track==r)).ToArray();
        PlotBounds=new(100,10,Math.Max(10,ActualWidth-112),rows.Length*22);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        dc.DrawRoundedRectangle((Brush)FindResource("CardBackgroundBrush"),null,PlotBounds,5,5);
        for(int i=0;i<rows.Length;i++)
        {
            var track=rows[i];double y=PlotBounds.Top+i*22+11;
            string name=track switch{ReplayEventTrack.YourDeaths=>context?.OwnId>0?"Your deaths":"No account",ReplayEventTrack.BlueDeaths=>"Blue deaths",ReplayEventTrack.RedDeaths=>"Red deaths",ReplayEventTrack.UnknownDeaths=>"Other deaths",ReplayEventTrack.Monsters=>"Monsters",_=>"Buildings"};
            Write(dc,name,new(0,y-7),track==ReplayEventTrack.YourDeaths?Gold:muted,96);
            dc.DrawLine(new Pen(grid,.5),new(PlotBounds.Left,y+11),new(PlotBounds.Right,y+11));
            int bins=Math.Max(1,(int)(PlotBounds.Width/20));
            foreach(var group in entries.Where(e=>e.Track==track&&e.Time<=Duration).GroupBy(e=>Math.Min(bins-1,(int)(e.Time/Duration*bins))))
            {
                var all=group.OrderBy(e=>e.Time).ToArray();var representative=all.OrderByDescending(e=>e.Priority).First();
                double x=PlotBounds.Left+(group.Key+.5)/bins*PlotBounds.Width;
                var color=track==ReplayEventTrack.YourDeaths?Gold:representative.Team==100?Blue:representative.Team==200?Red:muted;
                dc.DrawEllipse((Brush)FindResource("MainBackgroundBrush"),new Pen(color,track==ReplayEventTrack.YourDeaths?2:1),new(x,y),8,8);
                if(track is ReplayEventTrack.Monsters or ReplayEventTrack.Buildings)
                {
                    if(!icons.TryGetValue(representative.Icon,out var icon))icons[representative.Icon]=icon=new MatchEventIcon{Code=representative.Icon}.Source;
                    dc.DrawImage(icon,new Rect(x-6,y-6,12,12));
                }
                else{dc.DrawLine(new Pen(track==ReplayEventTrack.YourDeaths?Red:color,1.7),new(x-3,y-3),new(x+3,y+3));dc.DrawLine(new Pen(track==ReplayEventTrack.YourDeaths?Red:color,1.7),new(x-3,y+3),new(x+3,y-3));}
                if(all.Length>1){dc.DrawEllipse(Gold,null,new(x+6,y-6),6,6);Write(dc,all.Length>9?"+":all.Length.ToString(),new(x+3,y-12),Brushes.Black,12,9);}
                hits.Add((new Rect(x-9,y-10,19,20),all));
            }
        }
        int step=new[]{60,120,300,600,900,1800}.FirstOrDefault(s=>Duration/s<=Math.Max(2,PlotBounds.Width/70),3600);
        for(int t=0;t<=Duration;t+=step){double x=PlotBounds.Left+t/Duration*PlotBounds.Width;Write(dc,$"{t/60:00}:{t%60:00}",new(Math.Min(x,ActualWidth-36),PlotBounds.Bottom+4),muted,45,10);}
    }
    private void Write(DrawingContext dc,string text,Point point,Brush color,double width,int size=11)
    {
        var f=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {MaxTextWidth=Math.Max(1,width),MaxTextHeight=16,Trimming=TextTrimming.CharacterEllipsis};dc.DrawText(f,point);
    }
}
