using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private sealed record AssetTile(string Patch, string Kind, int Id, string Label);
    private readonly PurchaseTimeline _purchaseTimeline = new();
    private sealed record PurchaseCard(ItemChange Entry, string Patch, int Id, string Time, string Action, string Name);
    private ItemChange[] _purchaseChanges = Array.Empty<ItemChange>();
    private bool _changingPurchases;
    private int _artworkGeneration, _purchaseGeneration;
    private (string Player, string Opponent)? _artworkNames;
    private ImageSource? _playerArtwork, _opponentArtwork;
    private (PerformanceMatch Match, PerformanceTimeline? Timeline, int Player, int? Opponent, Dictionary<string, string> Catalog)? _purchaseIdentity;
    private PerformanceChart[] ComparisonCharts => new[] { _level, _experience, _lane, _csLane, _xpLane, _contextGold, _contextCs, _contextXp };
    private void InitializePurchaseTimeline()
    {
        PurchaseTimelineHost.Content = _purchaseTimeline;
        PurchaseMode.ItemsSource = new[] { "Purchases only", "All item changes" }; PurchaseMode.SelectedIndex = 0;
        _purchaseTimeline.EntrySelected += entry =>
        {
            PurchaseWindow.SelectedIndex = Math.Min(PurchaseWindow.Items.Count - 1, entry.Seconds / 120);
            if (Math.Abs(Replay.Value - entry.Seconds) < .001) RenderFrame(); else Replay.Value = entry.Seconds;
        };
    }
    private async Task OnArtworkDispatcher(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        if (Dispatcher.CheckAccess()) action();
        else try { await Dispatcher.InvokeAsync(action).Task.ConfigureAwait(false); }
            catch (TaskCanceledException) when (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) { }
    }
    private async void UpdateComparisonArtwork(PerformancePlayer player, PerformancePlayer? opponent)
    {
        var names = (Player: player.Champion, Opponent: opponent?.Champion ?? "");
        if (_artworkNames.HasValue && _artworkNames.Value == names) return;
        _artworkNames = names; int generation = ++_artworkGeneration;
        _playerArtwork = _opponentArtwork = null;
        foreach (var chart in ComparisonCharts)
        { chart.PrimaryChampion = names.Player; chart.SecondaryChampion = names.Opponent; chart.PrimaryPortrait = chart.SecondaryPortrait = null; chart.InvalidateVisual(); }
        _purchaseTimeline.PlayerPortrait = _purchaseTimeline.OpponentPortrait = null; _purchaseTimeline.InvalidateVisual();
        var images = await Task.WhenAll(ChampionPortrait.LoadImage(names.Player), names.Opponent.Length > 0 ? ChampionPortrait.LoadImage(names.Opponent) : Task.FromResult<ImageSource?>(null)).ConfigureAwait(false);
        await OnArtworkDispatcher(() =>
        {
            if (generation != _artworkGeneration || _lifetime.IsCancellationRequested) return;
            _playerArtwork = images[0]; _opponentArtwork = images[1];
            foreach (var chart in ComparisonCharts) { chart.PrimaryPortrait = images[0]; chart.SecondaryPortrait = images[1]; chart.InvalidateVisual(); }
            _purchaseTimeline.PlayerPortrait = images[0]; _purchaseTimeline.OpponentPortrait = images[1]; _purchaseTimeline.InvalidateVisual();
        });
    }
    private async void RenderPurchases(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent)
    {
        var identity = (match, _timeline, player.Id, opponent?.Id, _catalog);
        if (_purchaseIdentity.HasValue && _purchaseIdentity.Value == identity) return;
        bool sameScope = _purchaseIdentity is { } previous && ReferenceEquals(previous.Match, match) && ReferenceEquals(previous.Timeline, _timeline) && previous.Player == player.Id && previous.Opponent == opponent?.Id;
        _purchaseIdentity = identity; int generation = ++_purchaseGeneration;
        var changes = sameScope ? _purchaseChanges : PurchaseHistory.Select(match, player.Id, opponent?.Id, _timeline);
        _purchaseChanges = changes;
        _purchaseTimeline.PlayerId = player.Id; _purchaseTimeline.OpponentId = opponent?.Id;
        _purchaseTimeline.PlayerName = player.Champion; _purchaseTimeline.OpponentName = opponent?.Champion ?? "Opponent"; _purchaseTimeline.Duration = match.Seconds;
        _purchaseTimeline.PlayerPortrait = _playerArtwork; _purchaseTimeline.OpponentPortrait = _opponentArtwork;
        _purchaseTimeline.Names = _catalog.Where(p => p.Key.StartsWith("item:", StringComparison.Ordinal) && int.TryParse(p.Key[5..], out _) && !string.IsNullOrEmpty(p.Value)).ToDictionary(p => int.Parse(p.Key[5..]), p => p.Value);
        if (!sameScope) _purchaseTimeline.ClearImages(); else _purchaseTimeline.InvalidateVisual();
        _purchaseTimeline.CursorSeconds = Replay.Value;
        if (!sameScope)
        {
            _changingPurchases = true;
            PurchaseWindow.ItemsSource = Enumerable.Range(0, Math.Max(1, (match.Seconds + 119) / 120)).Select(i => new Option($"{Clock(i * 120)} – {Clock(Math.Min(match.Seconds, (i + 1) * 120))}", i * 120)).ToArray();
            PurchaseWindow.SelectedIndex = 0; _changingPurchases = false;
        }
        PurchasePlayerPortrait.Champion = player.Champion; PurchaseOpponentPortrait.Champion = opponent?.Champion ?? "";
        PurchasePlayerName.Text = player.Champion; PurchaseOpponentName.Text = opponent?.Champion ?? "No opponent";
        RefreshPurchasePresentation();
        int[] ids = changes.SelectMany(e => new[] { e.Item, e.BeforeItem }).Where(id => id > 0).Distinct().ToArray();
        await Task.WhenAll(ids.Select(async id =>
        {
            var image = await PerformanceAssetIcon.LoadImage(match.Patch, "item", id).ConfigureAwait(false);
            if (image != null) await OnArtworkDispatcher(() => { if (generation == _purchaseGeneration && !_lifetime.IsCancellationRequested) _purchaseTimeline.SetImage(id, image); });
        }));
    }
    private void PurchaseMode_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    { if (!_initializing && !_changingPurchases) RefreshPurchasePresentation(); }
    private void PurchaseWindow_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    { if (!_initializing && !_changingPurchases) RenderPurchaseWindow(); }
    private void PurchasePrevious_Click(object sender, RoutedEventArgs e) { if (PurchaseWindow.SelectedIndex > 0) PurchaseWindow.SelectedIndex--; }
    private void PurchaseNext_Click(object sender, RoutedEventArgs e) { if (PurchaseWindow.SelectedIndex + 1 < PurchaseWindow.Items.Count) PurchaseWindow.SelectedIndex++; }
    private void PurchaseCard_Click(object sender, RoutedEventArgs e)
    { if (((System.Windows.Controls.Button)sender).Tag is ItemChange entry) _purchaseTimeline.SelectEntry(entry); }
    private void RefreshPurchasePresentation()
    {
        bool all = PurchaseMode.SelectedIndex == 1;
        _purchaseTimeline.Entries = all ? _purchaseChanges : _purchaseChanges.Where(e => e.Kind == "ITEM_PURCHASED").ToArray();
        if (_purchaseTimeline.SelectedEntry is { } selected && !_purchaseTimeline.Entries.Contains(selected)) _purchaseTimeline.ResetSelection();
        _purchaseTimeline.CountLabel = all ? "changes" : "purchases";
        bool available = _timeline?.DetailVersion >= 2;
        PurchaseTimelineHost.Visibility = PurchaseWindowPanel.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        PurchaseStatus.Text = !available ? "Complete match analysis to see recorded item changes." :
            $"{_purchaseTimeline.Entries.Count(e => e.PlayerId == _purchaseTimeline.PlayerId)} player {_purchaseTimeline.CountLabel} · {_purchaseTimeline.Entries.Count(e => e.PlayerId == _purchaseTimeline.OpponentId)} opponent {_purchaseTimeline.CountLabel} · grouped markers open the detail below";
        RenderPurchaseWindow();
    }
    private void RenderPurchaseWindow()
    {
        if (Matches.SelectedItem is not PerformanceMatch match) return;
        int start = (PurchaseWindow.SelectedItem as Option)?.Value ?? 0;
        int end = Math.Min(match.Seconds, start + 120);
        _purchaseTimeline.FocusStart = start; _purchaseTimeline.FocusEnd = end; _purchaseTimeline.InvalidateVisual();
        PurchaseCard[] Cards(int? id) => _purchaseTimeline.Entries.Where(e => e.PlayerId == id && e.Seconds >= start && (e.Seconds < end || end == match.Seconds && e.Seconds == end))
            .Select(e => new PurchaseCard(e, match.Patch, e.IconId, Clock(e.Seconds), e.Action, e.Kind == "ITEM_UNDO" ? $"{CatalogName(e.BeforeItem, "item:")} → {CatalogName(e.Item, "item:")}" : CatalogName(e.Item, "item:"))).ToArray();
        var own = Cards(_purchaseTimeline.PlayerId); var enemy = Cards(_purchaseTimeline.OpponentId);
        PurchasePlayerItems.ItemsSource = own; PurchaseOpponentItems.ItemsSource = enemy;
        PurchasePlayerEmpty.Visibility = own.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PurchaseOpponentEmpty.Visibility = enemy.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PurchasePrevious.IsEnabled = PurchaseWindow.SelectedIndex > 0; PurchaseNext.IsEnabled = PurchaseWindow.SelectedIndex + 1 < PurchaseWindow.Items.Count;
    }

}
