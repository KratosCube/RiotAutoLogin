using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using RiotAutoLogin.Services;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Controls;

internal sealed class ReplayLibraryControl : UserControl
{
    private readonly ReplayLibrary library=new();
    private readonly Func<ReplaySavedGame[]> saved;
    private readonly ReplayAutoDownload? downloader;
    private readonly string? settingsPath;
    private readonly ReplayLibrarySettings settings;
    private readonly DataGrid files=new(){AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single,EnableRowVirtualization=true};
    private readonly TextBlock state=new(){TextWrapping=TextWrapping.Wrap},path=new(){TextWrapping=TextWrapping.Wrap},downloadState=new(){TextWrapping=TextWrapping.Wrap};
    private readonly CheckBox watch=new(){Content="Find downloaded replays automatically"},download=new(){Content="Auto-download the client's latest game (optional)"};
    private readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(700)},timer=new(){Interval=TimeSpan.FromSeconds(15)};
    private FileSystemWatcher? watcher;
    private bool active,busy,again,downloadBusy;
    private DateTimeOffset lastDownload;
    private CancellationTokenSource? session;
    internal event Action<ReplayLibraryEntry>? OpenReplay;
    internal sealed record Row(ReplayLibraryEntry Entry,ReplaySavedGame? Linked)
    {
        public string File=>Entry.File;
        public string Duration=>Entry.Duration;
        public string Champions=>Entry.Champions;
        public string State=>!Entry.Ready?Entry.Problem:Linked==null?"Local replay":"Matched saved game";
    }
    internal ReplayLibraryControl(Func<ReplaySavedGame[]> saved,ReplayAutoDownload? downloader=null,string? settingsPath=null)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/RiotAutoLogin;component/Controls/ReplayLibraryStyles.xaml",UriKind.Relative)});
        this.saved=saved;this.downloader=downloader;this.settingsPath=settingsPath;settings=ReplayLibrarySettings.Load(settingsPath);
        var root=new DockPanel{LastChildFill=true};Content=root;
        var head=new StackPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        head.Children.Add(new TextBlock{Text="Downloaded replays",FontSize=20,FontWeight=FontWeights.SemiBold});
        head.Children.Add(new TextBlock{Text="ROFL files stay in their folder. Matching games are linked automatically; Riot events load when you open a replay.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,8)});
        var controls=new WrapPanel();head.Children.Add(controls);
        Add(controls,"Choose folder",async ()=>
        {
            var dialog=new Microsoft.Win32.OpenFolderDialog{Title="League of Legends replay folder",InitialDirectory=Directory.Exists(settings.Folder)?settings.Folder:""};
            if(dialog.ShowDialog(Window.GetWindow(this))==true){settings.Folder=dialog.FolderName;Save();AttachWatcher();await RefreshAsync();}
        });
        Add(controls,"Refresh",()=>RefreshAsync());Add(controls,"Open replay",()=>{OpenSelected();return Task.CompletedTask;});
        watch.IsChecked=settings.Watch;download.IsChecked=settings.AutoDownload;watch.Margin=download.Margin=new Thickness(0,8,16,4);
        head.Children.Add(watch);head.Children.Add(download);
        watch.Checked+=(_,_)=>SetWatch(true);watch.Unchecked+=(_,_)=>SetWatch(false);
        download.Checked+=(_,_)=>{settings.AutoDownload=true;Save();_=CheckDownloadAsync();};download.Unchecked+=(_,_)=>{settings.AutoDownload=false;Save();downloadState.Text="";};
        path.Margin=new Thickness(0,6,0,4);head.Children.Add(path);head.Children.Add(state);head.Children.Add(downloadState);
        foreach(var c in new[]{("Replay","File",180d),("Length","Duration",65d),("Association / status","State",250d),("Champions","Champions",300d)})
        {
            var cell=new Style(typeof(TextBlock));
            cell.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            cell.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.NoWrap));
            cell.Setters.Add(new Setter(ToolTipProperty,new Binding(c.Item2)));
            files.Columns.Add(new DataGridTextColumn{Header=c.Item1,Binding=new Binding(c.Item2),ElementStyle=cell,
                Width=c.Item2=="Champions"?new DataGridLength(1,DataGridLengthUnitType.Star):new DataGridLength(c.Item3),MinWidth=c.Item2=="Champions"?220:0});
        }
        files.MouseDoubleClick+=(_,_)=>OpenSelected();files.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){OpenSelected();e.Handled=true;}};root.Children.Add(files);
        debounce.Tick+=async (_,_)=>{debounce.Stop();await RefreshAsync();};
        timer.Tick+=async (_,_)=>
        {
            if(settings.Watch&&(watcher==null||Rows.Any(r=>r.Entry.Pending))){AttachWatcher();await RefreshAsync();}
            if(settings.AutoDownload&&DateTimeOffset.UtcNow-lastDownload>TimeSpan.FromSeconds(30))await CheckDownloadAsync();
        };
        Loaded+=async (_,_)=>{active=true;session=new();AttachWatcher();timer.Start();await RefreshAsync();if(settings.AutoDownload)await CheckDownloadAsync();};
        Unloaded+=(_,_)=>{active=false;session?.Cancel();session?.Dispose();timer.Stop();debounce.Stop();watcher?.Dispose();watcher=null;};
    }
    internal Row[] Rows {get;private set;}=Array.Empty<Row>();
    internal string StatusText=>state.Text;
    private static void Add(Panel p,string name,Func<Task> run)
    {
        var b=new Button{Content=name,Margin=new Thickness(0,0,8,4)};b.SetResourceReference(StyleProperty,"SecondaryButton");b.Click+=async (_,_)=>await run();p.Children.Add(b);
    }
    private void Save(){try{settings.Save(settingsPath);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){state.Text="Replay folder preferences could not be saved.";}}
    private void SetWatch(bool value){settings.Watch=value;Save();AttachWatcher();}
    private void AttachWatcher()
    {
        watcher?.Dispose();watcher=null;path.Text=settings.Folder;
        if(!active||!settings.Watch||!Directory.Exists(settings.Folder))return;
        try
        {
            watcher=new(settings.Folder){IncludeSubdirectories=false,NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};
            FileSystemEventHandler changed=(_,_)=>QueueRefresh();watcher.Created+=changed;watcher.Changed+=changed;watcher.Deleted+=changed;
            watcher.Renamed+=(_,_)=>QueueRefresh();watcher.Error+=(_,_)=>QueueRefresh();watcher.EnableRaisingEvents=true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){state.Text="Folder watching is unavailable; Refresh still works.";}
    }
    private void QueueRefresh(){if(!active)return;_=Dispatcher.InvokeAsync(()=>{if(active){debounce.Stop();debounce.Start();}},DispatcherPriority.Background);}
    internal async Task RefreshAsync()
    {
        if(busy){again=true;return;}busy=true;var token=session?.Token??CancellationToken.None;
        try
        {
            do
            {
                again=false;string folder=settings.Folder;var entries=await Task.Run(()=>library.Scan(folder,token),token);
                if(token.IsCancellationRequested)return;
                string? selected=(files.SelectedItem as Row)?.Entry.Path;var known=saved();
                Rows=entries.Select(e=>new Row(e,e.Replay==null?null:ReplayMapSource.FindSaved(e.Replay,known))).ToArray();
                files.ItemsSource=Rows;files.SelectedItem=Rows.FirstOrDefault(r=>r.Entry.Path==selected);
                state.Text=Directory.Exists(folder)?$"{Rows.Length} replays · {Rows.Count(r=>r.Linked!=null)} matched saved games":"Folder not found. Choose the folder where League saves your replays.";
            }while(again&&!token.IsCancellationRequested);
        }
        catch(OperationCanceledException){}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){state.Text="The replay folder could not be read. Choose another folder or retry.";}
        finally{busy=false;if(again&&active)QueueRefresh();}
    }
    private void OpenSelected(){if(files.SelectedItem is Row {Entry.Ready:true} row)OpenReplay?.Invoke(row.Entry);}
    private async Task CheckDownloadAsync()
    {
        if(!active||!settings.AutoDownload||downloader==null||downloadBusy)return;
        downloadBusy=true;lastDownload=DateTimeOffset.UtcNow;var token=session?.Token??default;
        try{string message=await downloader.CheckAsync(settings.Folder,token);if(active&&!token.IsCancellationRequested)downloadState.Text=message;}
        catch(OperationCanceledException){}
        finally{downloadBusy=false;}
    }
}
