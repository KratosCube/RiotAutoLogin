using RiotAutoLogin.Models;
using System;
using System.Linq;
using System.Windows.Controls;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private bool _pickChoices, _picksDirty = true;
    private void PickContext_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing && !_pickChoices) RenderPicks(true); }
    private void PickEnemy_Changed(object sender, SelectionChangedEventArgs e) { if (!_initializing && !_pickChoices) RenderPicks(false); }
    private void RenderPicks(bool choices)
    {
        if (_initializing) return;
        _picksDirty = false;
        int queue = (PickQueue.SelectedItem as Option)?.Value ?? 420;
        string role = PickRole.SelectedItem?.ToString() ?? "MIDDLE";
        var filter = Filter() with { Queue = queue, Role = role, Champion = "" };
        var sample = PerformanceAnalysis.Select(_history.Games.Values, filter, DateTimeOffset.UtcNow);
        if (choices)
        {
            _pickChoices = true;
            string previous = PickEnemy.SelectedItem?.ToString() ?? "No specific opponent";
            PickEnemy.ItemsSource = new[] { "No specific opponent" }.Concat(sample.Select(g => MatchReview.RoleOpponent(g, g.Own)?.Champion)
                .Where(c => !string.IsNullOrEmpty(c)).Cast<string>().Distinct().OrderBy(c => c)).ToArray();
            PickEnemy.SelectedItem = PickEnemy.Items.Contains(previous) ? previous : "No specific opponent";
            _pickChoices = false;
        }
        string enemy = PickEnemy.SelectedIndex <= 0 ? "" : PickEnemy.SelectedItem?.ToString() ?? "";
        var recommendations = MatchReview.Recommend(sample, queue, role, enemy);
        string? selected = (PickGrid.SelectedItem as PickRecommendation)?.Champion;
        PickGrid.ItemsSource = recommendations;
        PickGrid.SelectedItem = recommendations.FirstOrDefault(r => r.Champion == selected) ?? recommendations.FirstOrDefault();
        _intervals.Items = recommendations.Take(5).ToArray();
        _intervals.Height = _intervals.Items.Length == 0 ? 70 : _intervals.Items.Length * 42 + 52;
        _intervals.InvalidateVisual();
        int supported = recommendations.Count(r => r.Supported);
        PickSummary.Text = recommendations.Length == 0 ? "No eligible games in this queue, role and period. Import your history to start." :
            $"{recommendations.Sum(r => r.Games)} eligible games · {recommendations.Length} champions · {supported} with at least 5 games" +
            (supported == 0 ? ". No supported pick yet; current rows are exploratory." : $". Leading supported option: {recommendations.First(r => r.Supported).Champion}.");
        if (recommendations.Length == 0) { PickPortrait.Champion = ""; PickTitle.Text = "Your evidence will appear here"; PickEvidence.Text = "No sample yet"; PickReason.Text = "Sync history, then choose the queue and role you intend to play. Recommendations never scan other players or spend extra Riot API calls."; }
    }
    private void Pick_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PickGrid.SelectedItem is not PickRecommendation pick) return;
        PickPortrait.Champion = pick.Champion;
        PickTitle.Text = pick.Champion + " · " + pick.Role;
        PickEvidence.Text = $"{pick.Evidence} · {pick.Record} · observed {pick.WinRate:F1}% · 95% Wilson interval {pick.Interval}\nRecent: {pick.Form} · matchup: {pick.Matchup}";
        PickReason.Text = pick.Reason;
    }
}
