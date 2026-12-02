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
    private int _artworkGeneration, _purchaseGeneration;
    private (string Player, string Opponent)? _artworkNames;
    private ImageSource? _playerArtwork, _opponentArtwork;
    private (PerformanceMatch Match, PerformanceTimeline? Timeline, int Player, int? Opponent, Dictionary<string, string> Catalog)? _purchaseIdentity;
    private PerformanceChart[] ComparisonCharts => new[] { _level, _experience, _lane, _csLane, _xpLane, _contextGold, _contextCs, _contextXp };
    private void InitializePurchaseTimeline()
    {
        PurchaseTimelineHost.Content = _purchaseTimeline;
        _purchaseTimeline.EntrySelected += entry => { if (Math.Abs(Replay.Value - entry.Seconds) < .001) RenderFrame(); else Replay.Value = entry.Seconds; };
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
        var changes = sameScope ? _purchaseTimeline.Entries : PurchaseHistory.Select(match, player.Id, opponent?.Id, _timeline);
        _purchaseTimeline.Entries = changes; _purchaseTimeline.PlayerId = player.Id; _purchaseTimeline.OpponentId = opponent?.Id;
        _purchaseTimeline.PlayerName = player.Champion; _purchaseTimeline.OpponentName = opponent?.Champion ?? "Opponent"; _purchaseTimeline.Duration = match.Seconds;
        _purchaseTimeline.PlayerPortrait = _playerArtwork; _purchaseTimeline.OpponentPortrait = _opponentArtwork;
        _purchaseTimeline.Names = _catalog.Where(p => p.Key.StartsWith("item:", StringComparison.Ordinal) && int.TryParse(p.Key[5..], out _) && !string.IsNullOrEmpty(p.Value)).ToDictionary(p => int.Parse(p.Key[5..]), p => p.Value);
        if (!sameScope) _purchaseTimeline.ClearImages(); else _purchaseTimeline.InvalidateVisual();
        _purchaseTimeline.CursorSeconds = Replay.Value;
        bool available = _timeline?.DetailVersion >= 2;
        PurchaseTimelineHost.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        PurchaseStatus.Text = !available ? "Complete match analysis to see recorded item changes." : changes.Length == 0 ? "No recorded item changes for this comparison." :
            $"{changes.Count(e => e.PlayerId == player.Id)} player changes · {changes.Count(e => e.PlayerId == opponent?.Id)} opponent changes · shared game time";
        int[] ids = changes.SelectMany(e => new[] { e.Item, e.BeforeItem }).Where(id => id > 0).Distinct().ToArray();
        await Task.WhenAll(ids.Select(async id =>
        {
            var image = await PerformanceAssetIcon.LoadImage(match.Patch, "item", id).ConfigureAwait(false);
            if (image != null) await OnArtworkDispatcher(() => { if (generation == _purchaseGeneration && !_lifetime.IsCancellationRequested) _purchaseTimeline.SetImage(id, image); });
        }));
    }
}
