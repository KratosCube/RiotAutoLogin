using RiotAutoLogin.Services;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// One reserved square keeps rows stable while an image loads or is unavailable.
public sealed class ChampionPortrait : Border
{
    public static readonly DependencyProperty ChampionProperty = DependencyProperty.Register(nameof(Champion), typeof(string), typeof(ChampionPortrait),
        new PropertyMetadata("", (d, _) => ((ChampionPortrait)d).Refresh()));
    public string Champion { get => (string)GetValue(ChampionProperty); set => SetValue(ChampionProperty, value); }
    internal static Func<string, Task<ImageSource?>> LoadImage { get; set; } = ChampionPortraitAssets.GetAsync;
    private readonly System.Windows.Controls.Image _image = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly TextBlock _fallback = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(155, 176, 196)), IsHitTestVisible = false };
    private int _generation;
    internal int CompletedImageRequests { get; private set; }
    internal bool HasImage => _image.Source != null;
    internal ImageSource? PortraitSource => _image.Source;

    static ChampionPortrait()
    {
        // Metadata defaults let DataTemplate dimensions win over constructor local values.
        WidthProperty.OverrideMetadata(typeof(ChampionPortrait), new FrameworkPropertyMetadata(32.0));
        HeightProperty.OverrideMetadata(typeof(ChampionPortrait), new FrameworkPropertyMetadata(32.0));
    }
    public ChampionPortrait()
    {
        CornerRadius = new CornerRadius(6);
        Background = new SolidColorBrush(Color.FromRgb(28, 43, 58));
        BorderBrush = new SolidColorBrush(Color.FromRgb(56, 76, 96)); BorderThickness = new Thickness(1);
        var grid = new Grid(); grid.Children.Add(_fallback); grid.Children.Add(_image); Child = grid;
        SizeChanged += (_, _) => grid.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)), 5, 5);
        Loaded += (_, _) => Refresh(); IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        Unloaded += (_, _) => ++_generation;
    }
    private async void Refresh()
    {
        int generation = ++_generation;
        string name = Champion ?? "";
        _image.Source = null; _fallback.Visibility = Visibility.Visible;
        _fallback.Text = string.IsNullOrWhiteSpace(name) ? "—" : new string(name.Where(char.IsLetterOrDigit).Take(2).Select(char.ToUpperInvariant).ToArray());
        System.Windows.Automation.AutomationProperties.SetName(this, string.IsNullOrWhiteSpace(name) ? "No champion selected" : name + " portrait");
        if (!IsLoaded || !IsVisible || string.IsNullOrWhiteSpace(name)) return;
        var image = await LoadImage(name).ConfigureAwait(false);
        // Always marshal explicitly: callers outside a dispatcher callback may have no synchronization context.
        void Apply()
        {
            CompletedImageRequests++;
            // Recycled history rows and rapid player changes must not show a stale portrait.
            if (generation == _generation && IsLoaded && Champion == name) { _image.Source = image; _fallback.Visibility = image == null ? Visibility.Visible : Visibility.Hidden; }
        }
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        if (Dispatcher.CheckAccess()) Apply();
        else
        {
            try { await Dispatcher.InvokeAsync(Apply).Task.ConfigureAwait(false); }
            catch (TaskCanceledException) when (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) { }
        }
    }
}
