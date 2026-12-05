using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RiotAutoLogin.Controls;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using Application=System.Windows.Application;
using Brush=System.Windows.Media.Brush;
using Point=System.Windows.Point;
using Size=System.Windows.Size;
using Color=System.Windows.Media.Color;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using TabControl=System.Windows.Controls.TabControl;
using Panel=System.Windows.Controls.Panel;
using Control=System.Windows.Controls.Control;

internal static class ReplayMapUiChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    internal static void Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"map-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var analytics=new PerformanceView(()=>Array.Empty<Account>(),default);
        Check(((Button)analytics.FindName("OpenLocalReplay")).IsEnabled,"Local replay opening must not depend on importing account history.");
        var match=ReplayMapFixture.Match();string file=Path.Combine(dir,"EUN1_123.rofl");ReplayMapFixture.Write(file);
        var data=ReplayMapReader.Read(file,match,default);
        // Add an explicitly synthetic attachment to exercise the native renderer.
        data.Players[3]=new ReplayMapReader.Player("Yuumi",100){Samples=data.Players[3].Samples};
        data.Attachments.Add(new(3,2,20,40,40));
        var timeline=new PerformanceTimeline();
        timeline.Plays.Add(new ReviewEvent {Kind="BUILDING_KILL",TimestampMs=30000,BuildingTeam=100,BuildingType="TOWER_BUILDING",TowerType="OUTER_TURRET",PositionX=981,PositionZ=10441});
        timeline.Plays.Add(new ReviewEvent {Kind="CHAMPION_KILL",Victim=1,TimestampMs=30000,PositionX=6000,PositionZ=6000});
        var window=new ReplayMapTestHost(match,timeline,false,Path.Combine(dir,"cache"));
        try
        {
            window.SetPreviewData(data);
            var surface=window.Surface;
            // Asset validation is optional offline. CI downloads the exact pinned
            // assets ahead of this test, so screenshots use the real map.
            string assets=Path.Combine("build","replay-assets");
            foreach(string key in ReplayMapAssets.Paths.Keys)
            {
                string path=Path.Combine(assets,key+".png");
                if(!File.Exists(path))continue;
                var image=Load(path);
                if(key=="Map"){Check(image.PixelWidth==image.PixelHeight&&image.PixelWidth>=256,"Minimap must be square and sufficiently detailed.");surface.MapImage=image;}
                else surface.Images[key]=image;
            }
            foreach(string champion in ReplayMapFixture.Champions)
                surface.Images[champion]=Load(Path.Combine(AppContext.BaseDirectory,"Fixtures","Portraits",champion+".png"));
            surface.Images["Yuumi"]=surface.Images["Lulu"]; // test-only stand-in; never production artwork
            window.MinWidth=600;window.Show();
            foreach(var size in new[]{(1050d,830d),(740d,590d),(600d,700d),(1440d,900d)})
            {
                window.Width=size.Item1;window.Height=size.Item2;window.UpdateLayout();
                window.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);window.UpdateLayout();
                Check(surface.ActualWidth>300&&surface.ActualHeight>100,"Compact layout must retain map space.");
                var cursor=window.TimeSlider;Check(cursor.ActualWidth>40,"Playback slider must remain reachable.");
                var mapBounds=surface.TransformToAncestor(window.View).TransformBounds(new Rect(surface.RenderSize));
                var timelineBounds=window.View.VisualTimeline.TransformToAncestor(window.View).TransformBounds(new Rect(window.View.VisualTimeline.RenderSize));
                if(window.View.IsSideBySide)
                {
                    Check(Math.Abs(surface.ActualWidth-surface.ActualHeight)<1,"Wide layouts must give the map a square viewport without letterboxed side strips.");
                    Check(surface.ActualHeight>=window.View.ActualHeight*.65,"The square map must retain most of the available viewer height.");
                    Check(timelineBounds.Left>=mapBounds.Right,"Wide layouts put event playback beside the map rather than below it.");
                }
                else Check(timelineBounds.Top>=mapBounds.Bottom,"Compact windows must stack playback below the map.");
                if(size.Item1==740)Check(window.View.IsSideBySide&&surface.ActualHeight>=350,"The smallest desktop window must retain a substantial square map beside playback.");
                foreach(var element in Descendants(window).OfType<Control>().Where(c=>c.IsVisible&&c is Button or ComboBox or Slider))
                {
                    var bounds=element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
                    Check(bounds.Left>=-1&&bounds.Right<=window.ActualWidth+1&&bounds.Bottom<=window.ActualHeight+1,"Replay controls must fit the native window.");
                }
                double mapHeightBeforeLayers=surface.ActualHeight;
                var layersButton=Descendants(window).OfType<Button>().Single(b=>Equals(b.Content,"Layers"));
                layersButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
                Check(Descendants(window).OfType<CheckBox>().Any(c=>c.IsVisible&&Equals(c.Content,"Activity markers"))&&surface.ActualHeight>100,"Layer options must remain reachable on compact layouts without replacing the map.");
                if(window.View.IsSideBySide)Check(Math.Abs(surface.ActualHeight-mapHeightBeforeLayers)<1,"Opening filters must not shrink the wide map.");
                layersButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
                cursor.Value=30;surface.InvalidateVisual();window.UpdateLayout();
                AccountGridChecks.Capture(window,$"replay-map-{size.Item1:0}-preview.png");
            }
            // Exercise the actual zoom controls and the same projection used by
            // marker clicks and drawing, rather than a cosmetic image resize.
            var plus=Descendants(window).OfType<Button>().Single(b=>Equals(b.Content,"+"));
            plus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Render(surface);
            Check(surface.Zoom>1,"Zoom in must change the map camera.");
            var fillButton=Descendants(window).OfType<Button>().Single(b=>Equals(b.Content,"Fill"));
            fillButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Render(surface);
            Check(surface.MapRect.Width+1>=surface.ActualWidth&&surface.MapRect.Height+1>=surface.ActualHeight,"Fill must cover the available viewport without stretching the terrain.");
            var world=new ReplayInkPoint(.5,.5);var screen=surface.MapToScreen(world);var backToMap=surface.ScreenToMap(screen);
            Check(Math.Abs(world.X-backToMap.X)<.000001&&Math.Abs(world.Y-backToMap.Y)<.000001,"Zoomed input must invert the render projection.");
            var rootPlayer=data.Players[2];var located=ReplayMapReader.At(rootPlayer,window.TimeSlider.Value)!.Value;
            var normalized=ReplayMapProjection.Normalize(located.Point.X,located.Point.Z);
            var target=surface.MapToScreen(new(normalized.X,normalized.Y));
            // Focus the visible champion before hit-testing, independently of
            // which part of the map was centered by the previous fill action.
            surface.ZoomAt(2,new Point(surface.ActualWidth/2,surface.ActualHeight/2));
            target=surface.MapToScreen(new(normalized.X,normalized.Y));
            surface.PanViewport(surface.ActualWidth/2-target.X,surface.ActualHeight/2-target.Y);Render(surface);
            target=surface.MapToScreen(new(normalized.X,normalized.Y));
            Check(surface.SelectMarkerAt(target)&&surface.SelectedPlayer==2,"Champion hit testing must follow zoom and pan.");
            surface.DrawingMode=true;var midpoint=new Point(surface.ActualWidth/2,surface.ActualHeight/2);var inkAt=surface.ScreenToMap(midpoint);
            Check(surface.BeginDrawing(midpoint),"Drawing is available in the zoomed viewport.");surface.ContinueDrawing(new Point(midpoint.X+12,midpoint.Y+8));surface.FinishStroke();
            surface.PanViewport(15,-12);Render(surface);var projected=surface.MapToScreen(inkAt);backToMap=surface.ScreenToMap(projected);
            Check(Math.Abs(backToMap.X-inkAt.X)<.000001&&surface.Drawing.Strokes[0].Points[0]==inkAt,"Pan preserves drawings at their recorded normalized terrain position.");
            surface.DrawingMode=false;AccountGridChecks.Capture(window,"replay-map-zoom-preview.png");surface.Drawing.Clear();surface.ClearSelection();
            var fitButton=Descendants(window).OfType<Button>().Single(b=>Equals(b.Content,"Fit"));fitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Render(surface);
            Check(surface.Zoom==1&&surface.MarkerDetails.Count(t=>t.Contains("team")&&t.Contains("position"))==10,"Fit restores the full map and all ten champions.");
            var sameData=surface.Data;surface.ZoomAt(2,new Point(surface.ActualWidth/2,surface.ActualHeight/2));
            window.Width=600;window.UpdateLayout();Render(surface);Check(!window.View.IsSideBySide&&surface.Zoom==2&&ReferenceEquals(surface.Data,sameData),"Compact reflow preserves the same replay and zoom.");
            window.Width=1050;window.UpdateLayout();Render(surface);Check(window.View.IsSideBySide&&surface.Zoom==2&&ReferenceEquals(surface.Data,sameData),"Wide reflow restores the square map without resetting camera or replay.");
            surface.FitViewport();Render(surface);
            foreach(double scale in new[]{1d,1.25,1.5,2d})
            {
                var probe=new ReplayMapView.MapSurface{Data=data,Time=30,MapImage=surface.MapImage};
                foreach(var image in surface.Images)probe.Images[image.Key]=image.Value;
                VisualTreeHelper.SetRootDpi(probe,new DpiScale(scale,scale));
                probe.Measure(new Size(500,500));probe.Arrange(new Rect(0,0,500,500));probe.UpdateLayout();
                var bitmap=new RenderTargetBitmap((int)(500*scale),(int)(500*scale),96*scale,96*scale,PixelFormats.Pbgra32);bitmap.Render(probe);
                Check(probe.ActualWidth==probe.ActualHeight&&Math.Abs(VisualTreeHelper.GetDpi(probe).DpiScaleX-scale)<.001&&probe.MarkerDetails.Count>=50,"DPI scaling must propagate to the actual rendered square map and its markers.");
                if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                {
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output=File.Create(Path.Combine("build",$"replay-map-dpi-{scale*100:0}-preview.png"));png.Save(output);
                }
            }
            window.Width=1050;window.Height=830;window.UpdateLayout();
            // Exact hit lists are the same ones used for clickable details.
            window.TimeSlider.Value=31;Render(surface);Check(surface.MarkerDetails.Any(t=>t.Contains("Death recorded")),"Recorded deaths have a distinct clickable map marker.");
            window.TimeSlider.Value=20;Render(surface);Check(!surface.MarkerDetails.Any(t=>t.Contains("Death recorded")),"Seeking before the death removes its marker.");
            var drawButton=Descendants(window).OfType<Button>().Single(b=>Equals(b.Content,"Draw"));
            drawButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
            Check(surface.DrawingMode&&Descendants(window).OfType<Button>().Any(b=>b.IsVisible&&Equals(b.Content,"Undo")),"Draw exposes the annotation toolbar.");
            var center=new Point(surface.ActualWidth/2,surface.ActualHeight/2);
            Check(surface.BeginDrawing(center),"The native surface accepts map-relative drawing input.");
            surface.ContinueDrawing(new Point(center.X+40,center.Y+20));surface.FinishStroke();Render(surface);
            Check(surface.Drawing.Strokes.Count==1&&surface.Drawing.Strokes[0].Points.Count==2,"Native drawing uses the same bounded model as pointer input.");
            AccountGridChecks.Capture(window,"replay-map-drawing-preview.png");drawButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            window.TimeSlider.Value=30;Render(surface);Check(surface.MarkerDetails.Count(t=>t.Contains("team")&&t.Contains("position"))==10,"Show all ten champions, including attached Yuumi.");
            Check(surface.MarkerDetails.Any(t=>t.Contains("Attached to Jinx")),"Attachment must identify its decoded host.");
            Check(surface.MarkerDetails.Any(t=>t.Contains("Trinket ward")),"Active ward visible.");
            Check(!surface.MarkerDetails.Any(t=>t.Contains("Top outer turret")&&t.Contains("Blue")),"Destroyed turret hidden at its event time.");
            window.TimeSlider.Value=70;Render(surface);Check(!surface.MarkerDetails.Any(t=>t.Contains("Trinket ward")),"Expired ward hidden after seek forward.");
            Check(surface.MarkerDetails.Count(t=>t.Contains("team")&&t.Contains("position"))==10,"Idle champions must not disappear as observations age.");
            window.TimeSlider.Value=20;Render(surface);Check(surface.MarkerDetails.Any(t=>t.Contains("Trinket ward"))&&surface.MarkerDetails.Any(t=>t.Contains("Top outer turret")&&t.Contains("Blue")),"Seeking backwards restores ward and building.");
            surface.WardMode=1;window.TimeSlider.Value=70;Render(surface);Check(surface.MarkerDetails.Any(t=>t.Contains("Lifetime 00:50")),"Ward history keeps its actual lifetime.");
            surface.PlayerFilter=2;surface.SelectedPlayer=2;surface.ShowTrail=true;Render(surface);Check(surface.MarkerDetails.Count(t=>t.Contains("team")&&t.Contains("position"))==1,"Player filter applies to champions as well as wards.");
            surface.PlayerFilter=-1;surface.Team=200;Render(surface);Check(surface.MarkerDetails.Count(t=>t.Contains("Red team"))==5,"Team filter preserves five opposing champions.");
            surface.Team=0;surface.ShowOld=false;window.TimeSlider.Value=70;Render(surface);Check(!surface.MarkerDetails.Any(t=>t.Contains("Last known")),"Uncertain-position toggle hides only uncertain markers.");
            // Exercise the real asynchronous load/cache path, not SetPreviewData.
            Check(Await(StartLoad(window,file))&&!window.LoadFeedbackVisible&&window.TimeSlider.IsEnabled,"Opening a valid ROFL must dismiss feedback and enable playback.");
            Check(surface.Drawing.Strokes.Count==0,"Switching replay files clears the previous game drawings.");
            string wrong=Path.Combine(dir,"NA1_999.rofl");File.Copy(file,wrong);
            Check(Await(StartLoad(window,wrong))&&!window.LoadFeedbackVisible&&window.CurrentReplay?.Id=="NA1_999"&&window.CurrentTimeline==null,"A different replay must replace the selected game and discard its timeline.");
            window.TimeSlider.Value=30;Render(surface);
            Check(surface.MarkerDetails.Any(t=>t.Contains("Top outer turret")&&t.Contains("Blue")),"The old game's turret kill must not leak into another replay.");
            Check(Await(StartLoad(window,file))&&ReferenceEquals(window.CurrentTimeline,timeline),"Returning to the matching replay may reuse its saved timeline.");
            var standalone=new ReplayMapTestHost(null,null,false,Path.Combine(dir,"cache"));
            try
            {
                standalone.Show();Check(Await(StartLoad(standalone,wrong))&&standalone.CurrentReplay?.Players.Count==10&&standalone.CurrentTimeline==null,"Opening a local replay must work without any selected Analytics game.");
            }
            finally{standalone.Close();}
            string unsupported=Path.Combine(dir,"unsupported.rofl");var bytes=File.ReadAllBytes(file);bytes[15]=(byte)'9';File.WriteAllBytes(unsupported,bytes);
            Check(!Await(StartLoad(window,unsupported))&&window.LoadFeedbackText.Contains("96.23.841.8428")&&window.LoadFeedbackText.Contains(ReplayMapReader.Build),"Unsupported builds must display their actual version.");
            AccountGridChecks.Capture(window,"replay-map-load-error-preview.png");
            var stale=StartLoad(window,file);var latest=StartLoad(window,unsupported);
            Await(Task.WhenAll(stale,latest));
            Check(window.Surface.Data==null&&window.LoadFeedbackVisible&&window.LoadFeedbackText.Contains("96.23.841.8428"),"A superseded read must not overwrite the latest failure.");
            Check(Await(StartLoad(window,file))&&window.Surface.Data!=null&&!window.LoadFeedbackVisible,"Opening a valid replay after an error must recover normally.");
            var eventTimeline=new PerformanceTimeline{MapDetailVersion=1};
            var apiWindow=new ReplayMapTestHost(null,null,false,Path.Combine(dir,"cache"),events:(source,token)=>Task.FromResult(new ReplayTimelineResult(new ReplaySavedGame(source,eventTimeline),"Riot events loaded")));
            try{apiWindow.Show();Check(Await(StartLoad(apiWindow,file))&&ReferenceEquals(apiWindow.CurrentTimeline,eventTimeline),"Opening a replay must attach automatically retrieved, verified events without a JSON chooser.");}finally{apiWindow.Close();}
            var neutral=new PerformanceMatch{Id=match.Id,Map=11,Seconds=match.Seconds,OwnId=0,Players=match.Players};
            var eventsOnly=new ReplayMapTestHost(match,null,false,Path.Combine(dir,"cache"),events:(_,_)=>Task.FromResult(new ReplayTimelineResult(new ReplaySavedGame(neutral,timeline),"Riot events loaded")));
            try
            {
                eventsOnly.Show();var update=Descendants(eventsOnly).OfType<Button>().Single(b=>Equals(b.Content,"Update events"));
                Check(update.IsEnabled,"An identified match can request its visual events before a ROFL is downloaded.");
                update.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(ReferenceEquals(eventsOnly.CurrentTimeline,timeline)&&eventsOnly.Surface.Data==null&&eventsOnly.View.VisualTimeline.Entries.Any(e=>e.Track==ReplayEventTrack.YourDeaths),"A neutral API timeline preserves the known account's own death track without requiring decoded movement.");
            }
            finally{eventsOnly.Close();}
            match.Started=DateTimeOffset.UtcNow.ToUnixTimeSeconds();match.DetailVersion=2;timeline.DetailVersion=2;timeline.MapDetailVersion=1;
            var history=new PerformanceHistory();history.Games[match.Id]=match;history.Timelines[match.Id]=timeline;
            analytics.ShowFixture(new Account{GameName="Replay fixture",TagLine="TEST",Region="eun1"},history);
            var inlineHost=new Window{Content=analytics,Width=1280,Height=900,Background=(Brush)Application.Current.FindResource("MainBackgroundBrush")};
            try
            {
                inlineHost.Show();int windows=Application.Current.Windows.Count;
                Check(Await(analytics.Dispatcher.InvokeAsync(()=>analytics.OpenEmbeddedReplayAsync(file,false)).Task.Unwrap()),"Open replay embeds a reusable viewer in Analytics.");
                Check(Application.Current.Windows.Count==windows&&analytics.EmbeddedReplay!=null&&ReferenceEquals(Window.GetWindow(analytics.EmbeddedReplay),inlineHost),"Opening the map must not create another production window.");
                var embedded=analytics.EmbeddedReplay!;embedded.Surface.MapImage=surface.MapImage;foreach(var image in surface.Images)embedded.Surface.Images[image.Key]=image.Value;
                embedded.TimeSlider.Value=31;inlineHost.UpdateLayout();Render(embedded.Surface);
                var shared=(Slider)analytics.FindName("Replay");Check(Math.Abs(shared.Value-31)<.001,"Map playback shares the match analytics cursor.");
                shared.Value=65;Check(Math.Abs(embedded.TimeSlider.Value-65)<.001&&Math.Abs(embedded.VisualTimeline.CursorSeconds-65)<.001,"Seeking in match analytics updates both the map and its visual timeline.");
                ((ComboBox)analytics.FindName("ReviewPlayer")).SelectedIndex=6;
                Check(embedded.VisualTimeline.Entries.Any(e=>e.Track==ReplayEventTrack.YourDeaths&&e.Original.Victim==match.OwnId),"Inspecting another player must not replace the account's own death track.");
                Check(ReferenceEquals(((ContentControl)analytics.FindName("MatchReplayHost")).Content,embedded),"The map is inside the same selected match detail as its statistics.");
                Check(!Await(analytics.Dispatcher.InvokeAsync(()=>embedded.OpenReplayAsync(wrong,false)).Task.Unwrap())&&embedded.CurrentReplay?.Id==match.Id,"A match-bound map rejects another replay without changing the analytics identity.");
                Check(Await(analytics.Dispatcher.InvokeAsync(()=>embedded.OpenReplayAsync(file,false)).Task.Unwrap()),"Recover the bound map after a wrong-file selection.");
                embedded.TimeSlider.Value=30;inlineHost.UpdateLayout();Render(embedded.Surface);
                Check(!((FrameworkElement)analytics.FindName("AnalyticsFilters")).IsVisible&&embedded.Surface.ActualHeight>100&&embedded.VisualTimeline.IsVisible,"Matches replay mode hides unrelated account/import controls and keeps the event timeline visible.");
                Check(((TabControl)analytics.FindName("Workspace")).SelectedItem==analytics.FindName("ReviewTab"),"Local replays open under Matches, never in the Replays file library tab.");
                var detailPanel=(Panel)analytics.FindName("Detail");var replaySection=(FrameworkElement)analytics.FindName("MatchReplaySection");
                Check(detailPanel.Children.IndexOf((UIElement)analytics.FindName("GameplayCards"))<detailPanel.Children.IndexOf(replaySection),"The review summary and gameplay statistics must precede the replay map.");
                Check(embedded.IsSideBySide&&Math.Abs(embedded.Surface.ActualWidth-embedded.Surface.ActualHeight)<1,"A normal desktop match detail uses a large square map beside playback.");
                var fitted=embedded.Surface.MapRect;Check(Math.Abs(fitted.Width-embedded.Surface.ActualWidth)<1,"Full-map fit uses the whole square viewport without empty side margins.");
                AccountGridChecks.Capture(inlineHost,"replay-map-inline-preview.png");
                ((ScrollViewer)analytics.FindName("ReviewScroll")).ScrollToTop();inlineHost.UpdateLayout();
                AccountGridChecks.Capture(inlineHost,"replay-map-review-layout-preview.png");
            }
            finally{analytics.EmbeddedReplay?.Dispose();inlineHost.Close();}
            string librarySettings=Path.Combine(dir,"library.json");new ReplayLibrarySettings{Folder=dir,Watch=true}.Save(librarySettings);
            var replayLibrary=new ReplayLibraryControl(()=>new[]{new ReplaySavedGame(match,timeline)},settingsPath:librarySettings);
            var libraryHost=new Window{Content=replayLibrary,Width=960,Height=640,Background=(System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("MainBackgroundBrush"),Foreground=(System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("TextColorBrush")};
            try
            {
                libraryHost.Show();Await(libraryHost.Dispatcher.InvokeAsync(async ()=>{await replayLibrary.RefreshAsync();return true;}).Task.Unwrap());
                // Loaded may already be scanning; pump a second refresh through the queued follow-up.
                libraryHost.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
                var deadline=System.Diagnostics.Stopwatch.StartNew();
                while(replayLibrary.Rows.Length==0&&deadline.Elapsed<TimeSpan.FromSeconds(10)){libraryHost.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);System.Threading.Thread.Sleep(1);}
                Check(replayLibrary.Rows.Any(r=>r.Entry.File=="EUN1_123.rofl"&&r.Linked!=null),"The replay library must identify and associate downloaded files without decoding the game.");
                string discovered=Path.Combine(dir,"EUW1-456.rofl");ReplayMapFixture.Write(discovered);
                deadline.Restart();
                while(!replayLibrary.Rows.Any(r=>r.Entry.File=="EUW1-456.rofl")&&deadline.Elapsed<TimeSpan.FromSeconds(10)){libraryHost.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);System.Threading.Thread.Sleep(1);}
                Check(replayLibrary.Rows.Any(r=>r.Entry.File=="EUW1-456.rofl"&&r.Entry.Ready),"A filesystem event must discover a new completed replay without pressing Refresh.");
                AccountGridChecks.Capture(libraryHost,"replay-library-preview.png");
            }
            finally{libraryHost.Close();}
            Console.WriteLine("Standalone replay loading passed: no selected game, switching replay identity, safe timeline association, version errors, stale-load protection and recovery.");
            Console.WriteLine("Replay map native UI: portrait layout, narrow/wide controls, attachment, filters, stationary champions and reversible event seeking passed.");
        }
        finally{window.Close();Directory.Delete(dir,true);}
    }
    private static Task<bool> StartLoad(ReplayMapTestHost window,string path)=>
        window.Dispatcher.InvokeAsync(()=>window.OpenReplayAsync(path,false),System.Windows.Threading.DispatcherPriority.Normal).Task.Unwrap();
    private static T Await<T>(Task<T> task)
    {
        var timeout=System.Diagnostics.Stopwatch.StartNew();
        while(!task.IsCompleted)
        {
            // Process load continuations without running unrelated startup-idle
            // watchers or update prompts in the shared application fixture.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            if(timeout.Elapsed>TimeSpan.FromSeconds(30))throw new TimeoutException("Replay loading did not finish in the native UI check.");
            System.Threading.Thread.Sleep(1);
        }
        return task.GetAwaiter().GetResult();
    }
    private static BitmapImage Load(string path){var i=new BitmapImage();i.BeginInit();i.CacheOption=BitmapCacheOption.OnLoad;i.UriSource=new Uri(Path.GetFullPath(path));i.EndInit();i.Freeze();return i;}
    private static void Render(FrameworkElement element){element.InvalidateVisual();element.UpdateLayout();element.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Render);new RenderTargetBitmap(Math.Max(1,(int)element.ActualWidth),Math.Max(1,(int)element.ActualHeight),96,96,PixelFormats.Pbgra32).Render(element);}
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root){for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var c=VisualTreeHelper.GetChild(root,i);yield return c;foreach(var n in Descendants(c))yield return n;}}
}
