using RiotAutoLogin.Services;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// Fixed-size patch-aware item/rune/spell artwork; a numeric fallback preserves unknown saved IDs.
public sealed class PerformanceAssetIcon : Border
{
    public static readonly DependencyProperty PatchProperty = DependencyProperty.Register(nameof(Patch), typeof(string), typeof(PerformanceAssetIcon), new PropertyMetadata("", Changed));
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(PerformanceAssetIcon), new PropertyMetadata("item", Changed));
    public static readonly DependencyProperty AssetIdProperty = DependencyProperty.Register(nameof(AssetId), typeof(int), typeof(PerformanceAssetIcon), new PropertyMetadata(0, Changed));
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((PerformanceAssetIcon)d).Refresh();
    public string Patch { get => (string)GetValue(PatchProperty); set => SetValue(PatchProperty, value); }
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public int AssetId { get => (int)GetValue(AssetIdProperty); set => SetValue(AssetIdProperty, value); }
    internal static Func<string, string, int, Task<ImageSource?>> LoadImage { get; set; } = PerformanceIconAssets.GetAsync;
    private readonly System.Windows.Controls.Image _image = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly TextBlock _fallback = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(155, 176, 196)), IsHitTestVisible = false };
    private int _generation;
    internal int CompletedImageRequests { get; private set; }
    internal bool HasImage => _image.Source != null;
    internal ImageSource? AssetSource => _image.Source;

    static PerformanceAssetIcon()
    {
        // Metadata defaults let DataTemplate dimensions win over constructor local values.
        WidthProperty.OverrideMetadata(typeof(PerformanceAssetIcon), new FrameworkPropertyMetadata(32.0));
        HeightProperty.OverrideMetadata(typeof(PerformanceAssetIcon), new FrameworkPropertyMetadata(32.0));
    }
    public PerformanceAssetIcon()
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
        var key = (Patch: Patch ?? "", Kind: Kind ?? "", Id: AssetId);
        _image.Source = null; _fallback.Visibility = Visibility.Visible;
        _fallback.Text = key.Id > 0 ? key.Id.ToString() : "—"; _fallback.FontSize = 9;
        if (!System.Windows.Data.BindingOperations.IsDataBound(this, System.Windows.Automation.AutomationProperties.NameProperty))
            System.Windows.Automation.AutomationProperties.SetName(this, key.Kind + " " + key.Id);
        if (!IsLoaded || !IsVisible || key.Id <= 0) return;
        var image = await LoadImage(key.Patch, key.Kind, key.Id).ConfigureAwait(false);
        // Always marshal explicitly: callers outside a dispatcher callback may have no synchronization context.
        void Apply()
        {
            CompletedImageRequests++;
            // Recycled history rows and rapid player changes must not show a stale portrait.
            if (generation == _generation && IsLoaded && (Patch ?? "", Kind ?? "", AssetId) == key) { _image.Source = image; _fallback.Visibility = image == null ? Visibility.Visible : Visibility.Hidden; }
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
