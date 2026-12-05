using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// Decorative only: login remains a keyboard-accessible button above it.
public sealed class AccountCardArtwork : FrameworkElement
{
    internal static Func<AccountArtworkRequest, Task<AccountArtwork>> LoadArtwork { get; set; } = AccountArtworkAssets.GetAsync;
    private Account? _account;
    private ImageSource? _image;
    private int _generation;
    internal ImageSource? ArtworkImage => _image;
    internal int CompletedRequests { get; private set; }
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(AccountCardArtwork), new PropertyMetadata(""));
    public string Caption { get => (string)GetValue(CaptionProperty); private set => SetValue(CaptionProperty, value); }
    public AccountCardArtwork()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => { Watch(); _ = Dispatcher.InvokeAsync(Refresh, System.Windows.Threading.DispatcherPriority.Background); };
        Unloaded += (_, _) => { ++_generation; Unwatch(); };
        DataContextChanged += (_, _) => { Unwatch(); Clear(); if (IsLoaded) { Watch(); Refresh(); } };
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); else ++_generation; };
    }
    private void Watch() { if (ReferenceEquals(_account, DataContext)) return; Unwatch(); _account = DataContext as Account; if (_account != null) _account.PropertyChanged += Changed; }
    private void Unwatch() { if (_account != null) _account.PropertyChanged -= Changed; _account = null; }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(Account.AvatarPath) or nameof(Account.GameName) or nameof(Account.TagLine) or nameof(Account.Region))) return;
        void Apply() { if (ReferenceEquals(sender, _account)) { Clear(); Refresh(); } }
        if (Dispatcher.CheckAccess()) Apply();
        else if (!Dispatcher.HasShutdownStarted) _ = Dispatcher.InvokeAsync(Apply);
    }
    private void Clear() { ++_generation;_image = null;Caption = "";ToolTip = null;InvalidateVisual(); }
    private async void Refresh()
    {
        if (!IsLoaded || !IsVisible || DataContext is not Account account) return;
        int generation = ++_generation;
        var request = new AccountArtworkRequest(AnnualCsStore.Identity(account), account.AvatarPath);
        AccountArtwork artwork;
        try { artwork = await LoadArtwork(request).ConfigureAwait(false); }
        catch (Exception) { return; } // Decoration never interrupts signing in.
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        try
        {
            await Dispatcher.InvokeAsync(() =>
            {
                CompletedRequests++;
                if (generation != _generation || !IsLoaded || !IsVisible || !ReferenceEquals(DataContext, account) ||
                    request.Identity != AnnualCsStore.Identity(account) || request.AvatarPath != account.AvatarPath) return;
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
        dc.DrawImage(_image, new Rect((ActualWidth - w) * .55, (ActualHeight - h) * .4, w, h));
        dc.Pop();
    }
}
