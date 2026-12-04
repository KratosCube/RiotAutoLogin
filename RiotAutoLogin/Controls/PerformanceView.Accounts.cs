using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private sealed class Choice(Account account) : INotifyPropertyChanged
    {
        public Account Account { get; } = account;
        public string Identity => AnnualCsStore.Identity(Account);
        public string Label => $"{Account.GameName}#{Account.TagLine} · {Account.Region}";
        private bool _selected;
        public bool IsSelected { get => _selected; set { if (_selected != value) { _selected = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); } } }
        private string _coverage = "Saved history opens on Apply";
        public string Coverage { get => _coverage; set { _coverage = value; PropertyChanged?.Invoke(this, new(nameof(Coverage))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private Choice[] _accountChoices = Array.Empty<Choice>();
    private readonly Dictionary<string, PerformanceAccountHistory> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _accountErrors = new(StringComparer.Ordinal);
    private Dictionary<string, PerformanceHistory> _fixtureHistories = new(StringComparer.Ordinal);
    private HashSet<string> _selectedAccounts = new(StringComparer.Ordinal);
    private bool _hasSelection, _loadingAccounts, _refreshAccountsPending;
    private CancellationTokenSource? _loadWork;
    private int _batchCursor;
    private readonly Dictionary<string, PerformanceTimeline> _knownTimelines = new(StringComparer.Ordinal);
    private readonly Queue<string> _timelineOrder = new();
    private void RememberTimelines(IEnumerable<PerformanceAccountHistory> sources)
    {
        foreach (var pair in sources.SelectMany(s => s.History.Timelines).Where(p => p.Value.DetailVersion >= 2))
        {
            if (!_knownTimelines.ContainsKey(pair.Key)) _timelineOrder.Enqueue(pair.Key);
            _knownTimelines[pair.Key] = pair.Value;
            while (_knownTimelines.Count > 64) _knownTimelines.Remove(_timelineOrder.Dequeue());
        }
    }

    internal void RefreshAccounts()
    {
        if (_work != null) { _refreshAccountsPending = true; _work.Cancel(); return; }
        if (!_hasSelection)
        {
            var remembered = _store.LoadSelection();
            if (remembered != null) { _selectedAccounts = remembered.ToHashSet(StringComparer.Ordinal); _hasSelection = true; }
        }
        _accountChoices = _accounts().Where(a => !string.IsNullOrWhiteSpace(a.GameName) && !string.IsNullOrWhiteSpace(a.TagLine))
            .Select(a => new Choice(new Account { GameName = a.GameName, TagLine = a.TagLine, Region = a.Region }))
            .GroupBy(c => c.Identity).Select(g => g.First()).ToArray();
        if (!_hasSelection && _accountChoices.Length > 0) _selectedAccounts.Add(_accountChoices[0].Identity);
        _hasSelection = true;
        _selectedAccounts.IntersectWith(_accountChoices.Select(c => c.Identity));
        foreach (var choice in _accountChoices) { choice.IsSelected = _selectedAccounts.Contains(choice.Identity); if (_sources.TryGetValue(choice.Identity, out var saved)) choice.Coverage = $"{saved.History.Games.Count} saved games"; }
        AccountOptions.ItemsSource = _accountChoices; UpdateAccountPicker();
        if (_accountChoices.Length == 0)
        {
            _loadWork?.Cancel(); ++_generation; _loadingAccounts = false; _loadWork = null; _loadFailed = false; _sources.Clear(); _accountErrors.Clear(); _history = new(); Cancel.Visibility = Visibility.Collapsed;
            UpdateChoices(); Render(); UpdateImportButtons(); Status.Text = "Add an account with its Riot ID in Accounts to import statistics."; return;
        }
        if (!_loadingAccounts && _accountErrors.Count == 0 && _selectedAccounts.SetEquals(_sources.Keys))
        { if (_selectedAccounts.Count == 0) Status.Text = "Choose accounts to combine saved statistics."; UpdateImportButtons(); return; }
        int requested = _generation;
        _ = Dispatcher.InvokeAsync(() => requested == _generation ? LoadSelectedAccountsAsync(false) : Task.CompletedTask).Task.Unwrap();
    }
    private void Accounts_Click(object sender, RoutedEventArgs e)
    {
        foreach (var choice in _accountChoices) choice.IsSelected = _selectedAccounts.Contains(choice.Identity);
        AccountPopup.IsOpen = !AccountPopup.IsOpen;
    }
    private void AllAccounts_Click(object sender, RoutedEventArgs e) { foreach (var choice in _accountChoices) choice.IsSelected = true; }
    private void NoAccounts_Click(object sender, RoutedEventArgs e) { foreach (var choice in _accountChoices) choice.IsSelected = false; }
    private async void ApplyAccounts_Click(object sender, RoutedEventArgs e) => await ApplyAccountSelectionAsync();
    internal Task ApplyAccountSelectionAsync() => Dispatcher.InvokeAsync(async () =>
    {
        if (_work != null) return;
        _selectedAccounts = _accountChoices.Where(c => c.IsSelected).Select(c => c.Identity).ToHashSet(StringComparer.Ordinal);
        _hasSelection = true; AccountPopup.IsOpen = false;
        await LoadSelectedAccountsAsync(true);
    }).Task.Unwrap();
    private void UpdateAccountPicker()
    {
        Accounts.Content = _selectedAccounts.Count == 1 ? _accountChoices.FirstOrDefault(c => _selectedAccounts.Contains(c.Identity))?.Label ?? "Choose accounts ▾" :
            _selectedAccounts.Count > 1 ? $"{_selectedAccounts.Count} accounts selected ▾" : "Choose accounts ▾";
        Accounts.ToolTip = string.Join("\n", _accountChoices.Where(c => _selectedAccounts.Contains(c.Identity)).Select(c => c.Label));
        Sync.Content = _selectedAccounts.Count > 1 ? "Sync selected · 20 total" : "Sync latest 20";
        Sync.ToolTip = Older.ToolTip = "One explicit batch: at most 20 game entries total, divided across selected accounts and fetched sequentially with the shared API budget. Selection itself uses saved files only.";
    }
    private void UpdateImportButtons()
    {
        bool ready = !_loadingAccounts && _work == null && _sources.Count > 0 && !_fixture;
        Sync.IsEnabled = ready; Older.IsEnabled = ready && _sources.Values.Any(s => !s.History.EndReached);
    }
    private string ScopeStatus()
    {
        int unique = _history.UniqueMatches;
        string result = $"{_sources.Count}/{_selectedAccounts.Count} accounts loaded · {_history.Games.Length} account performances · {unique} unique matches · saved data only";
        if (_accountErrors.Count > 0) result += " · Unavailable: " + string.Join("; ", _accountErrors.Select(e => _accountChoices.FirstOrDefault(c => c.Identity == e.Key)?.Label + ": " + e.Value));
        return result;
    }
    private async Task LoadSelectedAccountsAsync(bool remember)
    {
        _loadWork?.Cancel(); int generation = ++_generation;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime); _loadWork = source;
        var wanted = _accountChoices.Where(c => _selectedAccounts.Contains(c.Identity)).ToArray();
        var cached = _sources.Where(p => _selectedAccounts.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var known = new Dictionary<string, PerformanceTimeline>(_knownTimelines, StringComparer.Ordinal);
        _loadingAccounts = true; _loadFailed = false; _history = new(); _sources.Clear(); _accountErrors.Clear();
        ShowHistory(); UpdateChoices(); Render(); UpdateAccountPicker(); UpdateImportButtons(); Cancel.Visibility = Visibility.Visible;
        Status.Text = wanted.Length > 0 ? "Opening selected accounts' saved histories…" : "Choose accounts to combine saved statistics. Selecting accounts makes no Riot API calls.";
        try
        {
            var loaded = await Task.Run(() =>
            {
                var histories = new Dictionary<string, PerformanceAccountHistory>(StringComparer.Ordinal); var errors = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var choice in wanted)
                {
                    source.Token.ThrowIfCancellationRequested();
                    try
                    {
                        PerformanceHistory history = _fixture ? _fixtureHistories[choice.Identity] : cached.TryGetValue(choice.Identity, out var hit) ? hit.History : _store.Load(choice.Identity);
                        histories[choice.Identity] = new(choice.Identity, choice.Label, history);
                    }
                    catch (Exception ex) { errors[choice.Identity] = ex.Message + " Original history kept; uncheck/reselect after repair."; }
                }
                source.Token.ThrowIfCancellationRequested();
                return (Histories: histories, Errors: errors, View: PerformanceSelection.Build(histories.Values, known));
            }, source.Token);
            if (generation != _generation || source.IsCancellationRequested) return;
            foreach (var pair in loaded.Histories) _sources[pair.Key] = pair.Value;
            foreach (var pair in loaded.Errors) _accountErrors[pair.Key] = pair.Value;
            RememberTimelines(_sources.Values);
            _history = loaded.View; _loadFailed = wanted.Length > 0 && _sources.Count == 0;
            foreach (var choice in _accountChoices) choice.Coverage = _sources.TryGetValue(choice.Identity, out var saved) ? $"{saved.History.Games.Count} saved games" : _accountErrors.ContainsKey(choice.Identity) ? "History unavailable · original kept" : "Saved history opens on Apply";
            UpdateChoices(); Render(); Status.Text = wanted.Length == 0 ? "Choose accounts to combine saved statistics." : ScopeStatus();
            if (remember && !_fixture)
                try { _store.SaveSelection(_selectedAccounts); }
                catch (Exception ex) { Status.Text += " · Selection applied, but could not be remembered: " + ex.Message; }
        }
        catch (OperationCanceledException) { if (generation == _generation) Status.Text = "Loading paused. Apply the account selection again to reopen saved data."; }
        catch (Exception ex) { if (generation == _generation) { _loadFailed = true; Status.Text = "Saved histories could not be combined: " + ex.Message + " Original files were kept."; } }
        finally
        {
            if (generation == _generation) { _loadingAccounts = false; _loadWork = null; Cancel.Visibility = Visibility.Collapsed; UpdateImportButtons(); }
        }
    }
    internal void ShowFixtures(params (Account Account, PerformanceHistory History)[] accounts)
    {
        _loadWork?.Cancel(); _loadWork = null; ++_generation; _fixture = true; _loadingAccounts = false; _loadFailed = false; _hasSelection = true;
        _sources.Clear(); _accountErrors.Clear(); _knownTimelines.Clear(); _timelineOrder.Clear();
        _accountChoices = accounts.Select(a => new Choice(a.Account) { IsSelected = true }).ToArray();
        _fixtureHistories = accounts.ToDictionary(a => AnnualCsStore.Identity(a.Account), a => a.History, StringComparer.Ordinal);
        _selectedAccounts = _accountChoices.Select(c => c.Identity).ToHashSet(StringComparer.Ordinal);
        foreach (var choice in _accountChoices) _sources[choice.Identity] = new(choice.Identity, choice.Label, _fixtureHistories[choice.Identity]);
        AccountOptions.ItemsSource = _accountChoices; RememberTimelines(_sources.Values); _history = PerformanceSelection.Build(_sources.Values);
        UpdateAccountPicker(); UpdateChoices(); Render(); UpdateImportButtons(); Cancel.Visibility = Visibility.Collapsed; Status.Text = "UI fixture · no API calls";
    }
}
