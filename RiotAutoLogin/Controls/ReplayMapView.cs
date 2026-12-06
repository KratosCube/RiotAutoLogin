using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private ReplayTimelineService? replayEvents;
    private ReplayLibraryControl? replayLibrary;
    private ReplaySavedGame[] SavedReplayGames()=>_history.Games.Select(m=>new ReplaySavedGame(m,_history.Timelines.GetValueOrDefault(m.ReviewKey))).ToArray();
    private void EnsureReplayLibrary()
    {
        if(replayLibrary!=null)return;
        ReplayAutoDownload? downloader=_fixture?null:new((method,path,body,token)=>LCUService.ClientRequestAsync(method,path,body,token));
        replayLibrary=new ReplayLibraryControl(SavedReplayGames,downloader);
        replayLibrary.OpenReplay+=async entry=>await OpenEmbeddedReplayAsync(entry.Path);
        ReplayLibraryHost.Content=replayLibrary;
    }
    private ReplayMapView? replayViewer;
    private string? replayReviewKey;
    private bool syncReplayClock,replayOutsideFilters;
    private int replayOpenGeneration;
    private void CloseMatchReplay()
    {
        ++replayOpenGeneration;replayViewer?.Dispose();replayViewer=null;replayReviewKey=null;
        MatchReplayHost.Content=null;ReplayViewerHost.Content=null;ReplayViewerHost.Visibility=Visibility.Collapsed;
    }
    private void EnsureMatchReplay(PerformanceMatch match)
    {
        bool supported=match.Map is null or 11;MatchReplaySection.Visibility=supported?Visibility.Visible:Visibility.Collapsed;
        if(!supported){CloseMatchReplay();return;}
        if(replayReviewKey==match.ReviewKey&&replayViewer!=null){replayViewer.UseAnalysisContext(match,_timeline);return;}
        CreateReplayMap(match);
    }
    private ReplayMapView CreateReplayMap(PerformanceMatch? selected=null)
    {
        replayViewer?.Dispose();MatchReplayHost.Content=null;ReplayViewerHost.Content=null;
        var saved=_history.Games.Select(m=>new ReplaySavedGame(m,
            m.ReviewKey==selected?.ReviewKey?_timeline??_history.Timelines.GetValueOrDefault(m.ReviewKey):_history.Timelines.GetValueOrDefault(m.ReviewKey))).ToArray();
        if(!_fixture)replayEvents??=new ReplayTimelineService(RiotApiClient.Shared.GetAsync,ApiKeyManager.GetApiKey,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),BuildChannel.DataDirectoryName,"ReplayEvents"));
        var view=new ReplayMapView(selected,selected==null?null:_timeline,!_fixture&&selected!=null,savedGames:saved,
            events:_fixture?null:replayEvents!.ReadAsync,discoveryFolder:ReplayLibrarySettings.Load().Folder,embedded:selected==null,matchBound:selected!=null);
        replayViewer=view;replayReviewKey=selected?.ReviewKey;
        view.BackRequested+=ShowHistory;
        if(selected!=null)
        {
            ReplayViewerHost.Visibility=Visibility.Collapsed;MatchReplayHost.Content=view;
            view.CursorChanged+=seconds=>
            {
                if(!ReferenceEquals(replayViewer,view)||replayReviewKey!=(Matches.SelectedItem as PerformanceMatch)?.ReviewKey)return;
                syncReplayClock=true;try{Replay.Maximum=Math.Max(Replay.Maximum,view.TimeSlider.Maximum);if(Math.Abs(Replay.Value-seconds)>.001)Replay.Value=seconds;}finally{syncReplayClock=false;}
            };
            view.EventsLoaded+=(source,events)=>
            {
                if(!ReferenceEquals(replayViewer,view)||Matches.SelectedItem is not PerformanceMatch current||replayReviewKey!=current.ReviewKey||ReplayMapSource.FindSaved(source,new[]{new ReplaySavedGame(current,null)})==null)return;
                _timeline=events;_history.Timelines[current.ReviewKey]=events;DisplayTimeline();RenderPlayers();
            };
            view.Seek(Replay.Value);
        }
        else
        {
            _reviewOpen=false;HistoryPanel.Visibility=ReviewPanel.Visibility=Visibility.Collapsed;
            ReplayViewerHost.Visibility=Visibility.Visible;ReplayViewerHost.Content=view;
        }
        Workspace.SelectedItem=ReviewTab;UpdateWorkspace();return view;
    }
    internal async Task<bool> OpenEmbeddedReplayAsync(string path,bool loadAssets=true)
    {
        int generation=++replayOpenGeneration;var saved=SavedReplayGames();PerformanceMatch? replay=null;
        try{replay=await Task.Run(()=>ReplayMapReader.Inspect(path,_lifetime),_lifetime);}
        catch(OperationCanceledException){return false;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or KeyNotFoundException or ArgumentException){}
        if(generation!=replayOpenGeneration||_lifetime.IsCancellationRequested)return false;
        var linked=replay==null?null:ReplayMapSource.FindSaved(replay,saved.OrderByDescending(g=>g.Match.ReviewKey==(Matches.SelectedItem as PerformanceMatch)?.ReviewKey));
        ReplayMapView view;
        if(linked!=null)
        {
            if(!Matches.Items.Cast<PerformanceMatch>().Any(m=>m.ReviewKey==linked.Match.ReviewKey))
            {
                _rendering=true;try{Matches.ItemsSource=new[]{linked.Match}.Concat(Matches.Items.Cast<PerformanceMatch>()).ToArray();}finally{_rendering=false;}
                replayOutsideFilters=true;
            }
            OpenMatch(linked.Match);view=replayViewer!;
        }
        else view=CreateReplayMap();
        bool loaded=await view.OpenReplayAsync(path,loadAssets);
        if(ReferenceEquals(view,replayViewer)&&linked!=null)MatchReplaySection.BringIntoView();
        return loaded;
    }
    internal ReplayMapView? EmbeddedReplay=>replayViewer;
    private void OpenReplayMap_Click(object sender,RoutedEventArgs e)
    {
        if(Matches.SelectedItem is PerformanceMatch match){EnsureMatchReplay(match);MatchReplaySection.BringIntoView();}
    }
    private async void OpenLocalReplay_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Open a Summoner's Rift replay",Filter="League of Legends replay (*.rofl)|*.rofl",CheckFileExists=true};
        if(dialog.ShowDialog(Window.GetWindow(this))==true)await OpenEmbeddedReplayAsync(dialog.FileName);
    }
}

// The viewer owns its own time cursor; changing it does not change match-review
// filters or download anything using the player's Riot API key.
internal sealed partial class ReplayMapView : UserControl, IDisposable
{
    private PerformanceMatch? match,perspective;
    private readonly PerformanceMatch? boundMatch;
    private readonly ReplayEventTimeline eventTimeline=new();
    internal event Action<double>? CursorChanged;
    internal event Action<PerformanceMatch,PerformanceTimeline>? EventsLoaded;
    private readonly ReplaySavedGame[] savedGames;
    private readonly TextBlock subtitle=new(){TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly System.Windows.Controls.MenuItem importTimeline=new(){Header="Import timeline JSON (advanced)",IsEnabled=false};
    private readonly string? cacheDirectory;
    private readonly string? discoveryFolder;
    private readonly Func<PerformanceMatch,CancellationToken,Task<ReplayTimelineResult>>? events;
    private readonly TextBlock eventStatus=new(){TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
    private PerformanceMatch? replaySource;
    private readonly Button refreshEvents=new(){Content="Update events",IsEnabled=false};
    private int loadGeneration;
    private bool replaySelectionStarted;
    private CancellationTokenSource? activeLoad,sourceWork;
    internal event Action? BackRequested;
    private readonly Border loadFeedback=new(){CornerRadius=new CornerRadius(12),Padding=new Thickness(20),MaxWidth=420,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,BorderThickness=new Thickness(1)};
    private readonly TextBlock loadTitle=new(){FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock loadMessage=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly ProgressBar loadProgress=new(){Height=4,Margin=new Thickness(0,14,0,0),IsIndeterminate=false,Visibility=Visibility.Collapsed};
    private readonly Button cancelLoad=new(){Content="Cancel loading",Visibility=Visibility.Collapsed};
    private readonly MapSurface surface=new();
    internal bool IsSideBySide {get;private set;}
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed}, detail=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock clock=new(){FontSize=24,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,MinWidth=76};
    private readonly Slider time=new(){Minimum=0,Maximum=1,IsEnabled=false,IsMoveToPointEnabled=true,SmallChange=1,LargeChange=30,VerticalAlignment=VerticalAlignment.Center};
    private readonly Button open=new(){Content="Open replay"},play=new(){Content="▶ Play",IsEnabled=false,MinWidth=84};
    private readonly ComboBox speed=new(){ItemsSource=new[]{"0.5×","1×","2×","5×","10×","20×"},SelectedIndex=1,Width=75};
    private readonly ComboBox team=new(){ItemsSource=new[]{"Both teams","Blue team","Red team"},SelectedIndex=0,Width=115};
    private readonly ComboBox wardType=new(){ItemsSource=new[]{"All wards","Trinket ward","Support ward","Control ward","Unknown ward"},SelectedIndex=0,Width=128};
    private readonly ComboBox wardMode=new(){ItemsSource=new[]{"Active wards","Placed so far","All placements"},SelectedIndex=0,Width=130};
    private readonly ComboBox player=new(){Width=140};
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    private readonly Stopwatch elapsed=new();
    private readonly CancellationTokenSource lifetime=new();
    private readonly Brush muted=new SolidColorBrush(Color.FromRgb(157,174,190));
    private bool closed;
    private ReplayMapReader.Match? data;
    private PerformanceTimeline? timeline;
    private static readonly double[] Rates={.5,1,2,5,10,20};
    internal ReplayMapView(PerformanceMatch? match,PerformanceTimeline? timeline, bool discoverReplay=true, string? replayCacheDirectory=null, IEnumerable<ReplaySavedGame>? savedGames=null, Func<PerformanceMatch,CancellationToken,Task<ReplayTimelineResult>>? events=null, string? discoveryFolder=null,bool embedded=false,bool matchBound=false)
    {
        this.match=match;this.perspective=match;boundMatch=matchBound?match:null;this.timeline=timeline;
        replaySource=match;refreshEvents.IsEnabled=events!=null&&match!=null&&ReplayMapFiles.HasMatchName(match.Id);
        sourceWork=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        cacheDirectory=replayCacheDirectory;this.events=events;this.discoveryFolder=discoveryFolder;
        this.savedGames=(match==null?Array.Empty<ReplaySavedGame>():new[]{new ReplaySavedGame(match,timeline)}).Concat(savedGames??Array.Empty<ReplaySavedGame>()).ToArray();

        UseLayoutRounding=true;SnapsToDevicePixels=true;
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/RiotAutoLogin;component/Controls/ReplayMapStyles.xaml",UriKind.Relative)});
        Background=new SolidColorBrush(Color.FromRgb(16,23,31));Foreground=Brushes.White;
        var root=new DockPanel{Margin=new Thickness(embedded?4:14),LastChildFill=true};Content=root;
        var header=new StackPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var heading=new DockPanel{LastChildFill=true};header.Children.Add(heading);
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(actions,Dock.Right);heading.Children.Add(actions);
        if(embedded)Add(actions,Button("← Match history",()=>{BackRequested?.Invoke();return Task.CompletedTask;}));
        heading.Children.Add(new TextBlock{Text="Replay map",FontSize=18,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        subtitle.Text=match==null?"Open a local Summoner’s Rift replay":Summary(match,match.Seconds);subtitle.Foreground=muted;subtitle.Margin=new Thickness(0,4,0,0);header.Children.Add(subtitle);
        Add(actions,cancelLoad);cancelLoad.Click+=(_,_)=>activeLoad?.Cancel();
        Add(actions,open);open.Click+=async (_,_)=>await ChooseReplay();
        Add(actions,refreshEvents);refreshEvents.Click+=async (_,_)=>
        {
            if(replaySource!=null)await UpdateEvents(replaySource,loadGeneration,sourceWork?.Token??lifetime.Token);
        };
        // Manual JSON is an advanced fallback, not the normal event-loading flow.
        var advanced=new System.Windows.Controls.ContextMenu();
        importTimeline.Click+=async (_,_)=>await ImportTimeline();advanced.Items.Add(importTimeline);refreshEvents.ContextMenu=advanced;
        var mapChoice=new MenuItem{Header="Change minimap image"};mapChoice.Click+=async (_,_)=>await ChooseMap();advanced.Items.Add(mapChoice);
        ContextMenuService.SetShowOnDisabled(refreshEvents,true);
        ToolTipService.SetShowOnDisabled(refreshEvents,true);
        refreshEvents.ToolTip="Refresh Riot events. Right-click for advanced file options.";
        var layers=Button("Layers",()=>Task.CompletedTask);Add(actions,layers);
        var draw=Button("Draw",()=>Task.CompletedTask);Add(actions,draw);
        status.Foreground=muted;status.Margin=new Thickness(0,8,0,0);status.Text="Open any supported local Summoner’s Rift replay.";header.Children.Add(status);eventStatus.Foreground=muted;eventStatus.Margin=new Thickness(0,4,0,0);header.Children.Add(eventStatus);
        var workspace=new Grid();
        workspace.RowDefinitions.Add(new RowDefinition());workspace.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        workspace.ColumnDefinitions.Add(new ColumnDefinition());workspace.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});workspace.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(workspace);
        var bottom=new StackPanel();
        var sideScroll=new ScrollViewer{Content=bottom,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var playbackPane=new Border{Child=sideScroll,Padding=new Thickness(10),CornerRadius=new CornerRadius(10),Background=(Brush)FindResource("CardBackgroundBrush")};
        workspace.Children.Add(playbackPane);
        // Forward wheel input at pane boundaries to the surrounding match review.
        sideScroll.PreviewMouseWheel+=(_,e)=>
        {
            if(e.Delta>0&&sideScroll.VerticalOffset<=0||e.Delta<0&&sideScroll.VerticalOffset>=sideScroll.ScrollableHeight)
            {
                e.Handled=true;
                root.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta){RoutedEvent=UIElement.MouseWheelEvent,Source=root});
            }
        };
        var transport=new DockPanel{LastChildFill=false};bottom.Children.Add(transport);
        eventTimeline.TimeSelected+=seconds=>Seek(seconds,true);
        DockPanel.SetDock(play,Dock.Left);play.Margin=new Thickness(0,0,10,0);transport.Children.Add(play);
        DockPanel.SetDock(clock,Dock.Right);clock.Margin=new Thickness(12,0,0,0);transport.Children.Add(clock);
        DockPanel.SetDock(speed,Dock.Right);speed.MinWidth=72;speed.Width=74;speed.Margin=new Thickness(8,0,0,0);transport.Children.Add(speed);
        var seeking=new Grid{Margin=new Thickness(0,8,0,10)};
        seeking.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});seeking.ColumnDefinitions.Add(new ColumnDefinition());seeking.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});bottom.Children.Add(seeking);
        var back=Button("−30 s",()=>{time.Value=Math.Max(0,time.Value-30);return Task.CompletedTask;});
        var forward=Button("+30 s",()=>{time.Value=Math.Min(time.Maximum,time.Value+30);return Task.CompletedTask;});
        foreach(var b in new[]{back,forward}){b.Padding=new Thickness(8,4,8,4);b.MinHeight=30;b.FontSize=12;}
        back.Margin=new Thickness(0,0,8,0);forward.Margin=new Thickness(8,0,0,0);
        seeking.Children.Add(back);Grid.SetColumn(time,1);seeking.Children.Add(time);Grid.SetColumn(forward,2);seeking.Children.Add(forward);
        var filters=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        Toggle(filters,"Champions",true,v=>surface.ShowPlayers=v);
        Toggle(filters,"Activity markers",true,v=>surface.ShowActivity=v);
        Toggle(filters,"Wards",true,v=>surface.ShowWards=v);
        Toggle(filters,"Camps",true,v=>surface.ShowCamps=v);
        Toggle(filters,"Objectives",true,v=>surface.ShowObjectives=v);
        Toggle(filters,"Buildings",true,v=>surface.ShowBuildings=v);
        Toggle(filters,"Destroyed",false,v=>surface.ShowDestroyed=v);
        Toggle(filters,"Movement trail",false,v=>surface.ShowTrail=v);
        Toggle(filters,"Uncertain positions",true,v=>surface.ShowOld=v);
        var choices=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        Add(choices,team);Add(choices,wardType);Add(choices,wardMode);Add(choices,player);
        var inkTools=new WrapPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,6)};
        bottom.Children.Add(inkTools);
        var inkColor=new ComboBox{ItemsSource=new[]{"Gold ink","Blue ink","Pink ink"},SelectedIndex=0,Width=110};
        Add(inkTools,inkColor);inkColor.SelectionChanged+=(_,_)=>surface.InkColor=inkColor.SelectedIndex;
        Add(inkTools,Button("Undo",()=>{surface.Drawing.Undo();surface.InvalidateVisual();return Task.CompletedTask;}));
        Add(inkTools,Button("Clear",()=>{surface.Drawing.Clear();surface.InvalidateVisual();return Task.CompletedTask;}));
        inkTools.Children.Add(new TextBlock{Text="Drag on the map · drawings stay until cleared",Foreground=muted,VerticalAlignment=VerticalAlignment.Center});
        draw.Click+=(_,_)=>{surface.DrawingMode=!surface.DrawingMode;draw.Content=surface.DrawingMode?"Done drawing":"Draw";inkTools.Visibility=surface.DrawingMode?Visibility.Visible:Visibility.Collapsed;if(surface.DrawingMode)Pause();else surface.FinishStroke();};
        team.SelectionChanged+=(_,_)=>{surface.Team=team.SelectedIndex==1?100:team.SelectedIndex==2?200:0;surface.InvalidateVisual();};
        wardType.SelectionChanged+=(_,_)=>{surface.WardType=wardType.SelectedIndex<=0?"":wardType.SelectedItem?.ToString()??"";surface.InvalidateVisual();};
        wardMode.SelectionChanged+=(_,_)=>{surface.WardMode=wardMode.SelectedIndex;surface.InvalidateVisual();};
        player.SelectionChanged+=(_,_)=>{surface.PlayerFilter=player.SelectedIndex-1;surface.SelectedPlayer=surface.PlayerFilter;surface.InvalidateVisual();};
        var layout=new Grid{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        workspace.Children.Add(layout);layout.Children.Add(surface);
        var zoomPanel=new StackPanel{Orientation=Orientation.Horizontal};
        var zoomBadge=new TextBlock{MinWidth=42,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontSize=11};
        var zoomOut=Button("−",()=>{surface.ZoomBy(.8);surface.Focus();return Task.CompletedTask;});
        var zoomIn=Button("+",()=>{surface.ZoomBy(1.25);surface.Focus();return Task.CompletedTask;});
        var fill=Button("Fill",()=>{surface.FillViewport();surface.Focus();return Task.CompletedTask;});
        var fit=Button("Fit",()=>{surface.FitViewport();surface.Focus();return Task.CompletedTask;});
        System.Windows.Automation.AutomationProperties.SetName(zoomIn,"Zoom in on replay map");
        System.Windows.Automation.AutomationProperties.SetName(zoomOut,"Zoom out on replay map");
        zoomIn.ToolTip="Zoom in · Ctrl + mouse wheel zooms at the pointer";zoomOut.ToolTip="Zoom out";
        fit.ToolTip="Show the entire map (100%)";fill.ToolTip="Fill the viewport without stretching; drag to explore the cropped parts";
        foreach(var b in new[]{zoomOut,zoomIn,fill,fit}){b.Padding=new Thickness(8,4,8,4);b.MinHeight=28;b.Margin=new Thickness(2,0,2,0);}
        zoomPanel.Children.Add(zoomOut);zoomPanel.Children.Add(zoomBadge);zoomPanel.Children.Add(zoomIn);zoomPanel.Children.Add(fill);zoomPanel.Children.Add(fit);
        var zoomChrome=new Border{Child=zoomPanel,Background=new SolidColorBrush(Color.FromArgb(230,16,23,31)),BorderBrush=(Brush)FindResource("BorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(3),Margin=new Thickness(8),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom};
        layout.Children.Add(zoomChrome);
        void UpdateZoom()
        {
            bool ready=surface.Data!=null;zoomBadge.Text=Math.Round(surface.Zoom*100)+"%";
            zoomOut.IsEnabled=ready&&surface.Zoom>1.001;zoomIn.IsEnabled=ready&&surface.Zoom<ReplayMapViewport.MaxZoom-.001;fill.IsEnabled=fit.IsEnabled=ready;
        }
        surface.ViewportChanged+=UpdateZoom;UpdateZoom();
        var feedbackContent=new StackPanel();feedbackContent.Children.Add(loadTitle);feedbackContent.Children.Add(loadMessage);feedbackContent.Children.Add(loadProgress);
        loadFeedback.Background=(Brush)FindResource("CardBackgroundBrush");loadFeedback.Child=feedbackContent;layout.Children.Add(loadFeedback);
        ShowLoadFeedback(boundMatch!=null?"Add replay movement":"Open a replay", boundMatch!=null?"Open this game’s downloaded ROFL for movement. Update events loads its visual event timeline independently.":"Open a local replay. Supported League build: "+ReplayMapReader.Build+".",false,false);
        var sidebar=new Border{Background=(Brush)FindResource("CardBackgroundBrush"),CornerRadius=new CornerRadius(10),Padding=new Thickness(12),Margin=new Thickness(10,0,0,0),Visibility=Visibility.Collapsed};
        bottom.Children.Add(sidebar);
        var side=new StackPanel();sidebar.Child=side;
        side.Children.Add(new TextBlock{Text="Layers & filters",FontSize=16,FontWeight=FontWeights.SemiBold});
        side.Children.Add(filters);side.Children.Add(choices);
        side.Children.Add(new TextBlock{Text="× Death recorded · ↩ Recall recorded · ? Unconfirmed position jump. Markers remain for 8 seconds; they do not predict respawn.",Foreground=muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)});
        side.Children.Add(new TextBlock{Text="Dashed portraits show uncertain positions. Recall/respawn decoding is not yet available for the current profile.",Foreground=muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)});
        bottom.Children.Add(eventTimeline);
        var detailCard=new Border{Background=(Brush)FindResource("CardBackgroundBrush"),Padding=new Thickness(8),CornerRadius=new CornerRadius(8),Visibility=Visibility.Collapsed,Margin=new Thickness(0,6,0,0)};
        detailCard.Child=detail;bottom.Children.Add(detailCard);
        void Layout()
        {
            // Keep a useful 346px square beside a 320px control panel even in
            // the smallest desktop window; stack only when both cannot fit.
            bool wide=workspace.ActualWidth>=680;
            IsSideBySide=wide;
            subtitle.Visibility=ActualWidth<900&&boundMatch==null?Visibility.Collapsed:Visibility.Visible;
            if(wide)
            {
                double square=Math.Max(0,Math.Min(workspace.ActualHeight,workspace.ActualWidth-334));
                workspace.ColumnDefinitions[0].Width=new GridLength(square);workspace.ColumnDefinitions[1].Width=new GridLength(14);workspace.ColumnDefinitions[2].Width=new GridLength(1,GridUnitType.Star);
                layout.Width=layout.Height=square;
                Grid.SetRow(playbackPane,0);Grid.SetColumn(playbackPane,2);playbackPane.Margin=new Thickness(0);playbackPane.MaxHeight=double.PositiveInfinity;
            }
            else
            {
                workspace.ColumnDefinitions[0].Width=new GridLength(1,GridUnitType.Star);workspace.ColumnDefinitions[1].Width=workspace.ColumnDefinitions[2].Width=new GridLength(0);
                layout.Width=layout.Height=double.NaN;layout.HorizontalAlignment=HorizontalAlignment.Stretch;layout.VerticalAlignment=VerticalAlignment.Stretch;
                Grid.SetRow(playbackPane,1);Grid.SetColumn(playbackPane,0);playbackPane.Margin=new Thickness(0,10,0,0);playbackPane.MaxHeight=Math.Clamp(workspace.ActualHeight*.62,280,350);
            }
            if(wide){layout.HorizontalAlignment=HorizontalAlignment.Left;layout.VerticalAlignment=VerticalAlignment.Top;}
            sidebar.Margin=new Thickness(0,4,0,10);
        }
        SizeChanged+=(_,_)=>Layout();workspace.SizeChanged+=(_,_)=>Layout();
        layers.Click+=(_,_)=>{sidebar.Visibility=sidebar.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;if(sidebar.Visibility==Visibility.Collapsed)sideScroll.ScrollToTop();};
        Layout();
        surface.Selected+=value=>{detail.Text=value.Replace("\n"," · ");detailCard.Visibility=Visibility.Visible;};
        surface.SetEvents(timeline,match);
        time.ValueChanged+=(_,_)=>{clock.Text=Format(time.Value);surface.Time=time.Value;eventTimeline.CursorSeconds=time.Value;eventTimeline.InvalidateVisual();surface.InvalidateVisual();CursorChanged?.Invoke(time.Value);};
        clock.Text="00:00";RefreshEventTimeline();
        time.PreviewMouseLeftButtonDown+=(_,_)=>Pause();
        play.Click+=(_,_)=>{if(timer.IsEnabled)Pause();else{if(time.Value>=time.Maximum)time.Value=0;elapsed.Restart();timer.Start();play.Content="❚❚ Pause";}};
        timer.Tick+=(_,_)=>{double dt=elapsed.Elapsed.TotalSeconds;elapsed.Restart();time.Value=Math.Min(time.Maximum,time.Value+dt*Rates[Math.Clamp(speed.SelectedIndex,0,Rates.Length-1)]);if(time.Value>=time.Maximum)Pause();};
        Unloaded+=(_,_)=>{Pause();surface.FinishStroke();};
        Loaded+=async (_,_)=>
        {
            if(!discoverReplay||match==null)return;
            string folder=discoveryFolder??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"League of Legends","Replays");
            int generation=loadGeneration;
            string? path=await Task.Run(()=>ReplayMapFiles.Find(folder,match.Id));
            if(!closed&&!replaySelectionStarted&&generation==loadGeneration&&path!=null)await OpenReplayAsync(path);
        };
    }
    internal void SetPreviewData(ReplayMapReader.Match preview)
    {
        data=preview;surface.Data=preview;surface.FitViewport();surface.SetEvents(timeline,match);time.Maximum=preview.Duration;time.IsEnabled=play.IsEnabled=true;
        player.ItemsSource=new[]{"All players"}.Concat(preview.Players.Select(p=>p.Champion)).ToArray();player.SelectedIndex=0;
        RefreshEventTimeline();status.Visibility=Visibility.Visible;status.Text="Test data · not a decoded match";loadFeedback.Visibility=Visibility.Collapsed;surface.InvalidateVisual();
    }
    internal ReplayEventTimeline VisualTimeline=>eventTimeline;
    internal void Seek(double seconds,bool pause=false){if(pause)Pause();double next=Math.Clamp(seconds,0,time.Maximum);if(Math.Abs(time.Value-next)>.001)time.Value=next;}
    internal void UseAnalysisContext(PerformanceMatch context,PerformanceTimeline? events)
    {
        if(boundMatch!=null&&context.ReviewKey!=boundMatch.ReviewKey)return;
        if(ReferenceEquals(perspective,context)&&ReferenceEquals(timeline,events))return;
        perspective=context;timeline=events;surface.SetEvents(timeline,match??context);RefreshEventTimeline();surface.InvalidateVisual();
    }
    private void RefreshEventTimeline()
    {
        var owner=perspective!=null&&match!=null&&ReplayMapSource.FindSaved(match,new[]{new ReplaySavedGame(perspective,null)})!=null?perspective:match;
        double duration=Math.Max(1,Math.Max(data?.Duration??0,owner?.Seconds??0));
        time.Maximum=duration;time.IsEnabled=data!=null||timeline!=null;
        eventTimeline.SetContext(owner,timeline,duration,data);eventTimeline.CursorSeconds=time.Value;
    }
    internal MapSurface Surface=>surface;
    internal Slider TimeSlider=>time;
    public void Dispose(){if(closed)return;closed=true;sourceWork?.Cancel();activeLoad?.Cancel();lifetime.Cancel();Pause();surface.FinishStroke();sourceWork?.Dispose();lifetime.Dispose();}
    private static string Summary(PerformanceMatch context,double seconds)
    {
        string? champion=context.Players.FirstOrDefault(p=>p.Id==context.OwnId)?.Champion;
        return (champion==null?"":champion+" · ")+context.QueueLabel+" · "+Format(seconds)+(context.Started>0?" · "+DateTimeOffset.FromUnixTimeSeconds(context.Started).LocalDateTime.ToString("g"):"");
    }
    private static string Format(double t)=>$"{(int)t/60:00}:{(int)t%60:00}";
    private void Pause(){timer.Stop();elapsed.Stop();play.Content="▶ Play";}
    private void Add(Panel p,Control c){c.Margin=new Thickness(0,0,8,4);p.Children.Add(c);}
    private Button Button(string text,Func<Task> run)
    {
        var b=new Button{Content=text,Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,6,0)};
        b.Click+=async (_,_)=>await run();return b;
    }
    private void Toggle(Panel p,string name,bool value,Action<bool> apply)
    {
        var c=new CheckBox{Content=name,IsChecked=value,Foreground=Foreground,Margin=new Thickness(0,0,12,4),VerticalContentAlignment=VerticalAlignment.Center};
        c.Checked+=(_,_)=>{apply(true);surface.InvalidateVisual();};c.Unchecked+=(_,_)=>{apply(false);surface.InvalidateVisual();};p.Children.Add(c);
    }
    private void ShowLoadFeedback(string title,string message,bool busy,bool error)
    {
        loadTitle.Text=title;loadMessage.Text=message;
        loadFeedback.BorderBrush=error?(Brush)FindResource("WarningBrush"):(Brush)FindResource("BorderBrush");
        loadTitle.Foreground=error?(Brush)FindResource("WarningBrush"):Foreground;
        loadProgress.IsIndeterminate=busy;loadProgress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        loadFeedback.Visibility=Visibility.Visible;cancelLoad.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        status.Visibility=error?Visibility.Visible:Visibility.Collapsed;
        status.Foreground=error?(Brush)FindResource("WarningBrush"):muted;
    }
    private async Task ChooseReplay()
    {
        // A manual choice takes precedence over delayed automatic discovery.
        replaySelectionStarted=true;
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Open a Summoner’s Rift replay",Filter="League of Legends replay (*.rofl)|*.rofl",CheckFileExists=true};
        if(dialog.ShowDialog(Window.GetWindow(this))==true)await OpenReplayAsync(dialog.FileName);
    }
    internal string LoadFeedbackText=>loadTitle.Text+"\n"+loadMessage.Text;
    internal bool LoadFeedbackVisible=>loadFeedback.Visibility==Visibility.Visible;
    internal PerformanceMatch? CurrentReplay=>match;
    internal PerformanceTimeline? CurrentTimeline=>timeline;
    internal async Task<bool> OpenReplayAsync(string path,bool loadAssets=true)
    {
        replaySelectionStarted=true;
        int generation=++loadGeneration;activeLoad?.Cancel();sourceWork?.Cancel();sourceWork?.Dispose();sourceWork=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        using var request=CancellationTokenSource.CreateLinkedTokenSource(sourceWork.Token);activeLoad=request;
        var token=request.Token;
        bool Current()=>!closed&&generation==loadGeneration;
        Pause();open.IsEnabled=false;play.IsEnabled=false;time.IsEnabled=false;status.Visibility=Visibility.Collapsed;status.Text="Reading replay…";
        subtitle.Text="Local replay · "+Path.GetFileName(path);time.Value=0;time.Maximum=1;
        data=null;surface.Data=null;surface.FitViewport();surface.Drawing.Clear();surface.SetEvents(null,null);timeline=boundMatch==null?null:timeline;match=boundMatch;perspective=boundMatch;replaySource=boundMatch;RefreshEventTimeline();eventStatus.Text="";refreshEvents.IsEnabled=false;importTimeline.IsEnabled=false;surface.ClearSelection();detail.Text="Select a marker after the replay loads.";surface.InvalidateVisual();
        ShowLoadFeedback("Reading replay…",Path.GetFileName(path)+"\nThe replay is being processed locally. You can cancel this operation.",true,false);
        try
        {
            var replay=await Task.Run(()=>ReplayMapReader.Inspect(path,token),token);
            if(!Current())return false;
            token.ThrowIfCancellationRequested();
            if(boundMatch!=null&&ReplayMapSource.FindSaved(replay,new[]{new ReplaySavedGame(boundMatch,null)})==null)
                throw new InvalidDataException("This replay belongs to a different match. Choose this match's replay, or use Open replay from the match history to open another game.");
            if(savedGames.Any(c=>c.Match.Id==replay.Id&&c.Match.Map.HasValue&&c.Match.Map!=11))
                throw new InvalidDataException("This replay belongs to a different map. Only Summoner’s Rift is supported.");
            var linked=ReplayMapSource.FindSaved(replay,savedGames);
            var loaded=await ReplayMapCache.LoadAsync(path,replay,token,cacheDirectory);
            if(!Current())return false;
            token.ThrowIfCancellationRequested();
            match=linked?.Match??replay;perspective=linked?.Match??replay;replaySource=replay;timeline=linked?.Timeline;surface.SetEvents(timeline,match);
            refreshEvents.IsEnabled=events!=null&&ReplayMapFiles.HasMatchName(replay.Id);
            importTimeline.IsEnabled=linked!=null;
            importTimeline.ToolTip=importTimeline.IsEnabled?"Import events for this matched game":"Requires matching saved Analytics player data; local replay playback works independently.";

            subtitle.Text=(linked==null?"Local replay · "+Format(loaded.Duration):Summary(linked.Match,loaded.Duration))+" · League "+match.Patch;
            data=loaded;surface.Data=loaded;surface.FitViewport();surface.SetEvents(timeline,match);time.Maximum=loaded.Duration;time.Value=0;time.IsEnabled=play.IsEnabled=true;
            RefreshEventTimeline();player.ItemsSource=new[]{"All players"}.Concat(loaded.Players.Select(p=>p.Champion)).ToArray();player.SelectedIndex=0;
            status.Text=loaded.Notice;status.Visibility=string.IsNullOrWhiteSpace(loaded.Notice)?Visibility.Collapsed:Visibility.Visible;
            loadFeedback.Visibility=Visibility.Collapsed;loadProgress.IsIndeterminate=false;cancelLoad.Visibility=Visibility.Collapsed;open.IsEnabled=true;
            surface.InvalidateVisual();
            var cosmetics=loadAssets?LoadAssets(loaded,generation,token):Task.CompletedTask;
            var api=timeline?.MapDetailVersion>=1?Task.CompletedTask:UpdateEvents(replay,generation,token);
            if(timeline?.MapDetailVersion>=1)eventStatus.Text="Riot events · saved locally";
            await Task.WhenAll(cosmetics,api);
            return Current()&&!token.IsCancellationRequested;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested)
        {
            if(Current()){status.Text="Replay loading cancelled.";ShowLoadFeedback("Loading cancelled","Choose Open replay to try again.",false,false);}
            return false;
        }
        catch(Exception ex)
        {
            if(Current())
            {
                string reason=ex is InvalidDataException?ex.Message:
                    ex is FileNotFoundException?"The replay file could not be found. Choose it again.":
                    ex is IOException or UnauthorizedAccessException?"The replay could not be read. Check that the download is complete and the file is accessible.":
                    "The replay data could not be decoded. Check that the file is complete. Supported League build: "+ReplayMapReader.Build+".";
                status.Text="Replay could not be opened.";ShowLoadFeedback("Replay could not be opened",reason,false,true);
                Debug.WriteLine(ex);
            }
            return false;
        }
        finally
        {
            if(ReferenceEquals(activeLoad,request))activeLoad=null;
            if(Current()){open.IsEnabled=true;cancelLoad.Visibility=Visibility.Collapsed;loadProgress.IsIndeterminate=false;refreshEvents.IsEnabled=events!=null&&ReplayMapFiles.HasMatchName((replaySource??boundMatch)?.Id??"");}
        }
    }
    private async Task UpdateEvents(PerformanceMatch source,int generation,CancellationToken token)
    {
        if(events==null)return;
        refreshEvents.IsEnabled=false;eventStatus.Visibility=Visibility.Collapsed;eventStatus.Text="Loading Riot events…";
        try
        {
            var result=await events(source,token);
            if(closed||token.IsCancellationRequested||generation!=loadGeneration)return;
            bool accepted=result.Game!=null&&ReplayMapSource.FindSaved(source,new[]{result.Game})!=null;
            if(result.Game is {} game&&accepted)
            {
                match=game.Match;timeline=game.Timeline;importTimeline.IsEnabled=true;surface.SetEvents(timeline,match);RefreshEventTimeline();surface.InvalidateVisual();
                if(timeline!=null)EventsLoaded?.Invoke(game.Match,timeline);
                if(data!=null)subtitle.Text=Summary(perspective??match,data.Duration)+" · League "+match.Patch;
            }
            eventStatus.Visibility=accepted?Visibility.Collapsed:Visibility.Visible;
            eventStatus.Text=result.Game!=null&&!accepted?"Riot data does not match this replay and was not attached.":result.Message;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception){if(!closed&&generation==loadGeneration){eventStatus.Text="Riot events are unavailable; replay playback is available.";eventStatus.Visibility=Visibility.Visible;}}
        finally{if(!closed&&generation==loadGeneration)refreshEvents.IsEnabled=true;}
    }
    private async Task LoadAssets(ReplayMapReader.Match loaded,int generation,CancellationToken token)
    {
        async Task Assign(string key,Task<ImageSource?> task)
        {
            try
            {
                var img=await task;
                if(closed||token.IsCancellationRequested||generation!=loadGeneration||!ReferenceEquals(data,loaded))return;
                if(key=="Map")
                {
                    if(surface.MapImage==null)surface.MapImage=img;
                    if(surface.MapImage==null){status.Text+=" Map image unavailable · choose a current minimap image.";status.Visibility=Visibility.Visible;}
                }
                else if(img!=null)surface.Images[key]=img;
                surface.InvalidateVisual();
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){}
            catch(Exception){/* Keep missing cosmetic assets distinct from replay data. */}
        }
        var tasks=loaded.Players.Select(p=>Assign(p.Champion,ChampionPortraitAssets.GetAsync(p.Champion))).ToList();
        foreach(var key in ReplayMapAssets.Paths.Keys)tasks.Add(Assign(key,ReplayMapAssets.GetAsync(key,token)));
        await Task.WhenAll(tasks);
    }
    private async Task ChooseMap()
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Minimap image (*.png;*.jpg)|*.png;*.jpg;*.jpeg",CheckFileExists=true};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try
        {
            var image=await Task.Run(()=>
            {
                if(new FileInfo(dialog.FileName).Length>12*1024*1024)throw new InvalidDataException();
                using var f=File.OpenRead(dialog.FileName);
                var frame=BitmapFrame.Create(f,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                if(frame.PixelWidth!=frame.PixelHeight||frame.PixelWidth<256)throw new InvalidDataException();
                int width=Math.Min(2048,frame.PixelWidth);f.Position=0;
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth=width;bitmap.StreamSource=f;bitmap.EndInit();bitmap.Freeze();return bitmap;
            },lifetime.Token);
            if(closed)return;
            surface.MapImage=image;status.Visibility=Visibility.Visible;status.Text="Custom map image · alignment has not been verified.";surface.InvalidateVisual();
        }
        catch(OperationCanceledException) when(closed){}
        catch(Exception){if(!closed){status.Text="Choose a valid square minimap image of at least 256 pixels.";status.Visibility=Visibility.Visible;}}
    }
    private async Task ImportTimeline()
    {
        var selected=match;
        if(data==null||selected==null||!importTimeline.IsEnabled||!ReplayMapFiles.HasMatchName(selected.Id))return;
        int generation=loadGeneration;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Riot Match V5 timeline (*.json)|*.json",CheckFileExists=true};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try
        {
            var parsed=await Task.Run(()=>{
                if(new FileInfo(dialog.FileName).Length>32*1024*1024)throw new InvalidDataException();
                using var f=File.OpenRead(dialog.FileName);using var json=System.Text.Json.JsonDocument.Parse(f);
                if(json.RootElement.GetProperty("metadata").GetProperty("matchId").GetString()!=selected.Id)throw new InvalidDataException();
                return PerformanceParser.Timeline(json.RootElement,selected);
            });
            if(closed||generation!=loadGeneration)return;timeline=parsed;surface.SetEvents(parsed,match);RefreshEventTimeline();surface.InvalidateVisual();if(match!=null)EventsLoaded?.Invoke(match,parsed);status.Visibility=Visibility.Visible;status.Text="Match timeline imported. Building and plate events are available.";
        }
        catch(Exception){if(!closed&&generation==loadGeneration){status.Text="Could not import a valid timeline for this match.";status.Visibility=Visibility.Visible;}}
    }

    internal sealed partial class MapSurface : FrameworkElement
    {
        internal static readonly Brush Blue=new SolidColorBrush(Color.FromRgb(90,193,244)),Red=new SolidColorBrush(Color.FromRgb(242,125,133));
        private static readonly Brush Dark=new SolidColorBrush(Color.FromRgb(12,21,29));
        internal ReplayMapReader.Match? Data;
        internal ImageSource? MapImage;
        internal readonly Dictionary<string,ImageSource> Images=new();
        internal double Time;
        internal bool ShowActivity=true;
        internal bool ShowPlayers=true,ShowWards=true,ShowCamps=true,ShowObjectives=true,ShowBuildings=true,ShowDestroyed,ShowTrail,ShowOld=true;
        internal int Team,WardMode,PlayerFilter=-1;
        internal string WardType="";
        internal event Action<string>? Selected;
        private readonly List<(Point Center,double Radius,string Text,int Player,object Key)> hits=new();
        private object? selectedKey;
        internal bool HasSelection=>selectedKey!=null;
        internal void ClearSelection(){SelectedPlayer=-1;selectedKey=null;hits.Clear();}
        internal IReadOnlyList<string> MarkerDetails=>hits.Select(h=>h.Text).ToArray();
        internal int SelectedPlayer=-1;
        private double markerScale=1;
        private readonly Dictionary<Building,List<ReviewEvent>> events=new();
        private bool buildingEventsAvailable;
        private sealed record Building(string Name,int Team,string Kind,string Tier,ReplayMapReader.Position Position);
        private static readonly Building[] Buildings={
            new("Top outer turret",100,"turret","OUTER_TURRET",new(981,10441)),new("Top inner turret",100,"turret","INNER_TURRET",new(1512,6699)),new("Top base turret",100,"turret","BASE_TURRET",new(1169,4287)),
            new("Mid outer turret",100,"turret","OUTER_TURRET",new(5846,6396)),new("Mid inner turret",100,"turret","INNER_TURRET",new(5048,4812)),new("Mid base turret",100,"turret","BASE_TURRET",new(3651,3696)),
            new("Bot outer turret",100,"turret","OUTER_TURRET",new(10504,1029)),new("Bot inner turret",100,"turret","INNER_TURRET",new(6919,1483)),new("Bot base turret",100,"turret","BASE_TURRET",new(4281,1253)),
            new("Nexus turret",100,"turret","NEXUS_TURRET",new(1748,2270)),new("Nexus turret",100,"turret","NEXUS_TURRET",new(2177,1807)),
            new("Top inhibitor",100,"inhibitor","",new(1173,3583)),new("Mid inhibitor",100,"inhibitor","",new(3211,3218)),new("Bot inhibitor",100,"inhibitor","",new(3468,1231)),new("Nexus",100,"nexus","",new(1551,1660)),
            new("Top outer turret",200,"turret","OUTER_TURRET",new(4318,13875)),new("Top inner turret",200,"turret","INNER_TURRET",new(7943,13411)),new("Top base turret",200,"turret","BASE_TURRET",new(10481,13650)),
            new("Mid outer turret",200,"turret","OUTER_TURRET",new(8955,8510)),new("Mid inner turret",200,"turret","INNER_TURRET",new(9767,10113)),new("Mid base turret",200,"turret","BASE_TURRET",new(11134,11207)),
            new("Bot outer turret",200,"turret","OUTER_TURRET",new(13866,4505)),new("Bot inner turret",200,"turret","INNER_TURRET",new(13327,8226)),new("Bot base turret",200,"turret","BASE_TURRET",new(13624,10572)),
            new("Nexus turret",200,"turret","NEXUS_TURRET",new(13052,12612)),new("Nexus turret",200,"turret","NEXUS_TURRET",new(12611,13084)),
            new("Top inhibitor",200,"inhibitor","",new(11275,13657)),new("Mid inhibitor",200,"inhibitor","",new(11594,11670)),new("Bot inhibitor",200,"inhibitor","",new(13599,11320)),new("Nexus",200,"nexus","",new(13243,13235))
        };
        internal MapSurface()
        {
            ClipToBounds=true;Focusable=true;
            MouseLeftButtonDown+=HandlePointerDown;
            MouseMove+=HandlePointerMove;
            MouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured){EndPointer(MouseButton.Left,e.GetPosition(this));e.Handled=true;}};
            MouseRightButtonDown+=(_,e)=>{if(Data!=null){Focus();BeginPan(MouseButton.Right,e.GetPosition(this));e.Handled=true;}};
            MouseRightButtonUp+=(_,e)=>{if(IsMouseCaptured){EndPointer(MouseButton.Right,e.GetPosition(this));e.Handled=true;}};
            MouseWheel+=(_,e)=>{if(Data!=null&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){ZoomAt(Zoom*Math.Pow(1.25,e.Delta/120d),e.GetPosition(this));e.Handled=true;}};
            SizeChanged+=(_,_)=>{camera.Resize(ActualWidth,ActualHeight);ViewChanged();};
            ToolTip="Ctrl + wheel: zoom at pointer · drag: pan when zoomed · right-drag: pan while drawing · 0: fit";
            KeyDown+=(_,e)=>ViewportKey(e);
            LostMouseCapture+=(_,_)=>{Drawing.End();pointerStart=lastPointer=null;panButton=null;panning=dragged=false;};
            KeyDown+=(_,e)=>{if(DrawingMode&&e.Key==Key.Z&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){Drawing.Undo();InvalidateVisual();e.Handled=true;}};
        }
        private ReplayActivity[] activity=Array.Empty<ReplayActivity>();
        internal void SetEvents(PerformanceTimeline? timeline,PerformanceMatch? match=null)
        {
            activity=Data==null?Array.Empty<ReplayActivity>():ReplayMapActivity.Build(Data,match,timeline);
            events.Clear();buildingEventsAvailable=false;
            if(timeline==null)return;
            var applicable=timeline.Plays.Where(p=>p.Kind is "BUILDING_KILL" or "TURRET_PLATE_DESTROYED").ToArray();
            if(applicable.Length==0)return;
            foreach(var e in applicable)
            {
                if(e.PositionX is not {} x||e.PositionZ is not {} z||e.BuildingTeam is not (100 or 200))continue;
                string kind=e.Kind=="TURRET_PLATE_DESTROYED"||e.BuildingType=="TOWER_BUILDING"?"turret":e.BuildingType=="INHIBITOR_BUILDING"?"inhibitor":"";
                var q=new ReplayMapReader.Position(x,z);
                var candidates=Buildings.Where(b=>b.Team==e.BuildingTeam&&b.Kind==kind&&(string.IsNullOrEmpty(e.TowerType)||b.Tier==e.TowerType)).OrderBy(b=>b.Position.Distance(q)).ToArray();
                if(candidates.Length==0||candidates[0].Position.Distance(q)>200||candidates.Length>1&&candidates[1].Position.Distance(q)-candidates[0].Position.Distance(q)<100)continue;
                if(!events.TryGetValue(candidates[0],out var list))events[candidates[0]]=list=new();list.Add(e);
            }
            foreach(var list in events.Values)list.Sort((a,b)=>EventTime(a).CompareTo(EventTime(b)));
            buildingEventsAvailable=events.Values.Sum(l=>l.Count)==applicable.Length;
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);hits.Clear();double fitted=Math.Min(ActualWidth,ActualHeight);if(fitted<20)return;
            var rect=MapRect;double size=rect.Width;
            markerScale=Math.Clamp(fitted/480*Math.Sqrt(Zoom),.65,1.5);
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            dc.DrawRoundedRectangle(Dark,new Pen(Brushes.DimGray,1),rect,9,9);
            dc.PushClip(new RectangleGeometry(rect,9,9));
            if(MapImage!=null)dc.DrawImage(MapImage,rect);
            else { for(int i=1;i<10;i++){double offset=i*size/10;dc.DrawLine(new Pen(Brushes.DarkSlateGray,.6),new(rect.X+offset,rect.Y),new(rect.X+offset,rect.Bottom));dc.DrawLine(new Pen(Brushes.DarkSlateGray,.6),new(rect.X,rect.Y+offset),new(rect.Right,rect.Y+offset));} }
            Point XY(ReplayMapReader.Position p){var q=ReplayMapProjection.Normalize(p.X,p.Z);return new(rect.X+size*q.X,rect.Y+size*q.Y);}
            if(Data==null){dc.Pop();return;}
            var d=Data;
            if(ShowBuildings)foreach(var b in Buildings)
            {
                if(Team!=0&&Team!=b.Team)continue;
                var list=events.GetValueOrDefault(b)??new();
                var past=list.Where(e=>EventTime(e)<=Time).ToArray();
                var kill=past.LastOrDefault(e=>e.Kind=="BUILDING_KILL");
                bool destroyed=kill!=null&&(b.Kind!="inhibitor"||Time<EventTime(kill)+300);
                if(destroyed&&!ShowDestroyed)continue;
                bool uncertain=!buildingEventsAvailable||b.Kind=="nexus"||kill!=null&&!destroyed;
                int plates=past.Count(e=>e.Kind=="TURRET_PLATE_DESTROYED");
                string state=destroyed?"Destroyed "+Format(EventTime(kill!)):uncertain?"State not confirmed":"Standing";
                var p=XY(b.Position);var color=b.Team==100?Blue:Red;
                dc.PushOpacity(destroyed?.35:uncertain?.72:1);
                Icon(dc,p,b.Kind=="nexus"?12:9,color,null,b.Kind=="turret"?"♜":b.Kind=="inhibitor"?"◆":"✦",uncertain);
                if(plates>0&&!destroyed)Label(dc,"−"+plates,new(p.X,p.Y+14),9,Brushes.White);
                dc.Pop();
                hits.Add((p,11,(b.Team==100?"Blue":"Red")+" · "+b.Name+"\n"+state+(b.Kind=="turret"?"\nPlates destroyed: "+(buildingEventsAvailable||plates>0?plates.ToString():"Not recorded"):""),-1,b));
            }
            foreach(var anchor in ReplayMapReader.Anchors)
            {
                bool objective=anchor.Name=="Dragon";
                if(objective?!ShowObjectives:!ShowCamps)continue;
                var group=d.Camps.Where(c=>c.Name==anchor.Name).ToArray();
                var latest=group.Where(c=>c.Start<=Time).OrderBy(c=>c.Start).LastOrDefault();
                var camp=latest??new ReplayMapReader.Camp(anchor.Name,anchor.Point,0,null);
                bool waiting=latest!=null&&latest.End.HasValue&&Time<latest.End;
                var p=XY(camp.Point);string key=CampKey(camp.Name);
                string countdown=waiting?(camp.End.HasValue?Format(Math.Max(0,camp.End.Value-Time)):"…"):"";
                var color=waiting?Brushes.Gold:Brushes.LightGray;
                dc.PushOpacity(waiting?1:.72);
                Icon(dc,p,11,color,waiting?null:Images.GetValueOrDefault(key),waiting?"⌛":key switch{"Blue Buff"=>"◆","Red Buff"=>"♦","Dragon"=>"D","Gromp"=>"G","Wolves"=>"W","Raptors"=>"R",_=>"K"},!waiting);
                if(waiting)Label(dc,countdown,new(p.X,p.Y+16),10,Brushes.Gold);
                dc.Pop();hits.Add((p,13,camp.Name+"\n"+(waiting?"Respawning · "+countdown:"Monster state not confirmed")+(camp.End.HasValue&&waiting?"\nRecorded respawn: "+Format(camp.End.Value):""),-1,anchor.Name));
            }
            if(ShowWards)foreach(var w in d.Wards)
            {
                var owner=d.Players[w.Owner];
                if(Team!=0&&Team!=owner.Team||PlayerFilter>=0&&PlayerFilter!=w.Owner||WardType.Length>0&&WardType!=w.Type)continue;
                if(WardMode!=2&&w.Start>Time||WardMode==0&&w.End.HasValue&&w.End.Value<=Time)continue;
                var q=WardMode==0?w.Snapshots.LastOrDefault(s=>s.Time>=w.Start&&s.Time<=Time)?.Point??w.Point:w.Point;var p=XY(q);
                Brush color=w.Type switch{"Control ward"=>Brushes.HotPink,"Support ward"=>Brushes.MediumSeaGreen,"Trinket ward"=>Brushes.Gold,_=>Brushes.LightGray};
                dc.PushOpacity(w.Start>Time||w.End<=Time ? .4 : !w.End.HasValue ? .65 : 1);
                Icon(dc,p,7,owner.Team==100?Blue:Red,null,"",!w.End.HasValue);
                dc.DrawEllipse(color,null,p,3.8*markerScale,2.4*markerScale);dc.DrawEllipse(Dark,null,p,1.3*markerScale,1.3*markerScale);dc.Pop();
                hits.Add((p,8,w.Type+" · "+owner.Champion+"\nPlaced "+Format(w.Start)+"\n"+(w.End.HasValue?"Ended "+Format(w.End.Value):"End not recorded")+(w.End.HasValue?"\nLifetime "+Format(w.End.Value-w.Start):"\nLifetime unknown"),-1,w));
            }
            if(ShowPlayers)
            {
                // Render attached Yuumi last; a small visual offset prevents overlapping portraits.
                var links=d.Attachments.Where(a=>a.Start<=Time&&Time<a.End).ToDictionary(a=>a.Player,a=>a);
                for(int pass=0;pass<2;pass++)for(int i=0;i<d.Players.Length;i++)
                {
                    var player=d.Players[i];if(Team!=0&&player.Team!=Team||PlayerFilter>=0&&PlayerFilter!=i)continue;
                    bool attached=links.TryGetValue(i,out var link)&&Time<link.HostUntil;
                    if(attached!=(pass==1))continue;
                    var state=ReplayMapReader.At(attached?d.Players[link!.Host]:player,Time);
                    if(state==null)continue;var q=state.Value.Point;
                    bool uncertain=state.Value.Uncertain||links.ContainsKey(i)&&!attached;
                    if(!ShowOld&&uncertain)continue;
                    if(ShowTrail&&SelectedPlayer==i&&!attached)
                    {
                        // Bound per-frame work independently of match length.
                        // Sample the same reconstructed path used for portraits.
                        ReplayMapReader.LocatedPosition? prev=null;
                        var trailPen=new Pen(player.Team==100?Blue:Red,1.5);
                        for(double at=Math.Max(0,Time-15);at<=Time;at+=.25)
                        {
                            var next=ReplayMapReader.At(player,at);
                            if(prev is {} a&&next is {} b&&!a.Uncertain&&!b.Uncertain&&a.Point.Distance(b.Point)<900)
                                dc.DrawLine(trailPen,XY(a.Point),XY(b.Point));
                            prev=next;
                        }
                    }
                    var p=XY(q);if(attached){p.Offset(15*markerScale,-13*markerScale);}
                    var color=player.Team==100?Blue:Red;dc.PushOpacity(uncertain?.55:1);
                    Icon(dc,p,attached?10:SelectedPlayer==i?15:13,color,Images.GetValueOrDefault(player.Champion),player.Champion.Length>2?player.Champion[..2]:player.Champion,uncertain);
                    dc.Pop();hits.Add((p,14,player.Champion+"\n"+(player.Team==100?"Blue team":"Red team")+(attached?"\nAttached to "+d.Players[link!.Host].Champion:"")+(uncertain?"\nLast known / projected position":state.Value.Evidence==ReplayEvidence.Recorded?"\nRecorded position":"\nInterpolated between observations"),i,player));
                }
            }
            if(ShowActivity)foreach(var e in ReplayMapActivity.Recent(activity,Time))
            {
                var owner=d.Players[e.Player];if(Team!=0&&Team!=owner.Team||PlayerFilter>=0&&PlayerFilter!=e.Player||e.Uncertain&&!ShowOld)continue;
                var p=XY(e.Point);p.Offset(12*markerScale,12*markerScale);
                var brush=e.Kind=="Death"?Brushes.IndianRed:e.Kind=="Jump"?Brushes.Goldenrod:Brushes.DeepSkyBlue;
                Icon(dc,p,9,brush,null,e.Kind=="Death"?"×":e.Kind=="Recall"?"↩":e.Kind=="Jump"?"?":"+",e.Uncertain);
                hits.Add((p,11,owner.Champion+" · "+Format(e.Time)+"\n"+e.Description+(e.Uncertain?"\nPosition/cause uncertain":""),e.Player,e));
            }
            DrawInk(dc,rect);
            dc.Pop();
            if(selectedKey!=null)
            {
                var selected=hits.LastOrDefault(h=>Equals(h.Key,selectedKey));
                Selected?.Invoke(selected.Text??"Selected object is not visible at this time or with these filters.");
            }
        }
        private static double EventTime(ReviewEvent e)=>e.TimestampMs.HasValue?e.TimestampMs.Value/1000.0:e.Seconds;
        private static string CampKey(string name)=>name.EndsWith("Blue Buff")?"Blue Buff":name.EndsWith("Red Buff")?"Red Buff":name.Split(' ').Last();
        private void Icon(DrawingContext dc,Point p,double r,Brush border,ImageSource? image,string glyph,bool dashed)
        {
            r*=markerScale;
            dc.DrawEllipse(Dark,null,p,r+1,r+1);
            if(image!=null){dc.PushClip(new EllipseGeometry(p,r-1,r-1));dc.DrawImage(image,new Rect(p.X-r+1,p.Y-r+1,2*r-2,2*r-2));dc.Pop();}
            else if(glyph.Length>0)Label(dc,glyph,p,r*.95,Brushes.White);
            var pen=new Pen(border,1.7);if(dashed)pen.DashStyle=DashStyles.Dash;dc.DrawEllipse(null,pen,p,r,r);
        }
        private void Label(DrawingContext dc,string text,Point center,double size,Brush brush)
        {
            var f=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(f,new Point(center.X-f.Width/2,center.Y-f.Height/2));
        }
    }
}
