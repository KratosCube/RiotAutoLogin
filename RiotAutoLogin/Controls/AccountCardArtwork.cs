using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// Decorative only: login remains a keyboard-accessible button above it.
public sealed class AccountCardArtwork : FrameworkElement
{
    internal static Func<AccountArtworkRequest, Task<AccountArtwork>> LoadArtwork { get; set; } = AccountArtworkAssets.GetAsync;
    private Account? _account;
    private ImageSource? _image;
    private int _generation;
    private ScrollViewer? _scroll;
    private bool _inside = true;
    private AccountArtworkRequest? _requested;
    internal ImageSource? ArtworkImage => _image;
    internal int CompletedRequests { get; private set; }
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(AccountCardArtwork), new PropertyMetadata(""));
    public string Caption { get => (string)GetValue(CaptionProperty); private set => SetValue(CaptionProperty, value); }
    public static readonly DependencyProperty PixelSizeProperty = DependencyProperty.Register(nameof(PixelSize), typeof(int), typeof(AccountCardArtwork),
        new PropertyMetadata(768, (d, _) => { var art = (AccountCardArtwork)d;++art._generation;art._requested = null;art.Schedule(); }),
        value => value is int size && size is >= 128 and <= 1024);
    public int PixelSize { get => (int)GetValue(PixelSizeProperty); set => SetValue(PixelSizeProperty, value); }
    internal bool InArtworkViewport => InViewport();
    public AccountCardArtwork()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => { Watch(); Attach(); Schedule(true); };
        Unloaded += (_, _) => { Unwatch(); Detach(); Clear(); };
        DataContextChanged += (_, _) => { Unwatch(); Clear(); if (IsLoaded) { Watch(); Schedule(); } };
        IsVisibleChanged += (_, _) => { if (IsVisible) Schedule(true); else Clear(); };
        SizeChanged += (_, _) => UpdateViewport();
    }
    private void Attach()
    {
        Detach();
        for (DependencyObject? node = VisualTreeHelper.GetParent(this); node != null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer scroll) { _scroll = scroll;scroll.ScrollChanged += Scrolled;break; }
        _inside = InViewport();
    }
    private void Detach() { if (_scroll != null) _scroll.ScrollChanged -= Scrolled;_scroll = null; }
    private void Scrolled(object sender, ScrollChangedEventArgs e) { if (ReferenceEquals(e.OriginalSource, _scroll)) UpdateViewport(); }
    private bool InViewport()
    {
        if (_scroll == null) return true;
        if (ActualWidth <= 0 || ActualHeight <= 0 || _scroll.ActualWidth <= 0 || _scroll.ActualHeight <= 0) return false;
        try { return TransformToAncestor(_scroll).TransformBounds(new Rect(RenderSize)).IntersectsWith(new Rect(0, 0, _scroll.ActualWidth, _scroll.ActualHeight)); }
        catch (InvalidOperationException) { return false; }
    }
    private void UpdateViewport()
    {
        bool before = _inside;_inside = InViewport();
        if (!_inside && before) Clear();
        else if (_inside && (!before || _requested == null)) Schedule();
    }
    private void Schedule(bool force = false)
    {
        if (IsLoaded && IsVisible) _ = Dispatcher.InvokeAsync(() => Refresh(force), System.Windows.Threading.DispatcherPriority.Background);
    }
    private void Watch() { if (ReferenceEquals(_account, DataContext)) return; Unwatch(); _account = DataContext as Account; if (_account != null) _account.PropertyChanged += Changed; }
    private void Unwatch() { if (_account != null) _account.PropertyChanged -= Changed; _account = null; }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(Account.AvatarPath) or nameof(Account.GameName) or nameof(Account.TagLine) or nameof(Account.Region))) return;
        void Apply() { if (ReferenceEquals(sender, _account)) { Clear(); Schedule(); } }
        if (Dispatcher.CheckAccess()) Apply();
        else if (!Dispatcher.HasShutdownStarted) _ = Dispatcher.InvokeAsync(Apply);
    }
    private void Clear() { ++_generation;_requested = null;_image = null;Caption = "";ToolTip = null;InvalidateVisual(); }
    private async void Refresh(bool force)
    {
        if (!IsLoaded || !IsVisible || !InViewport() || DataContext is not Account account) return;
        var request = new AccountArtworkRequest(AnnualCsStore.Identity(account), account.AvatarPath, PixelSize);
        if (!force && _requested == request) return;
        _requested = request;
        int generation = ++_generation;
        AccountArtwork artwork;
        try { artwork = await LoadArtwork(request).ConfigureAwait(false); }
        catch (Exception) { return; } // Decoration never interrupts signing in.
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        try
        {
            await Dispatcher.InvokeAsync(() =>
            {
                CompletedRequests++;
                if (generation != _generation || !IsLoaded || !IsVisible || !InViewport() || !ReferenceEquals(DataContext, account) ||
                    request.Identity != AnnualCsStore.Identity(account) || request.AvatarPath != account.AvatarPath || request.PixelSize != PixelSize) return;
                _image = artwork.Image;Caption = artwork.Caption;ToolTip = artwork.Description;InvalidateVisual();
            }).Task.ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) { }
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_image == null || ActualWidth <= 0 || ActualHeight <= 0 || _image.Width <= 0 || _image.Height <= 0) return;
        double scale = Math.Max(ActualWidth / _image.Width, ActualHeight / _image.Height);
        double w = _image.Width * scale, h = _image.Height * scale;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 14, 14));
        // Short banners keep faces near the upper part of splash illustrations.
        dc.DrawImage(_image, new Rect((ActualWidth - w) * .55, (ActualHeight - h) * (PixelSize <= 512 ? .15 : .4), w, h));
        dc.Pop();
    }
}
