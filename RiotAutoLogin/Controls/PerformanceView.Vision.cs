using RiotAutoLogin.Models;
using System;
using System.Linq;
using System.Windows;

namespace RiotAutoLogin.Controls;

public partial class PerformanceView
{
    private sealed record VisionBarRow(string Time, int Player, int? Opponent, int Maximum)
    {
        public Visibility OpponentVisibility => Opponent.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }
    private sealed record VisionObjectiveRow(VisionObjective Event, string Title, string Detail, string Color);

    private void RenderVision(PerformanceMatch match, PerformancePlayer player, PerformancePlayer? opponent)
    {
        VisionPanel.Visibility = _timeline?.DetailVersion >= 2 ? Visibility.Visible : Visibility.Collapsed;
        if (VisionPanel.Visibility != Visibility.Visible) { VisionPlacedRows.ItemsSource = VisionClearedRows.ItemsSource = VisionObjectives.ItemsSource = null; return; }
        VisionPlayerPortrait.Champion = player.Champion; VisionOpponentPortrait.Champion = opponent?.Champion ?? "";
        VisionPlayerName.Text = player.Champion; VisionOpponentName.Text = opponent?.Champion ?? "No opponent selected";
        VisionOpponentPortrait.Visibility = opponent == null ? Visibility.Collapsed : Visibility.Visible;
        var bins = VisionReview.Buckets(match, player, opponent, _timeline);
        int placedMax = Math.Max(1, bins.Select(b => Math.Max(b.Placed, b.OpponentPlaced ?? 0)).DefaultIfEmpty().Max());
        int clearedMax = Math.Max(1, bins.Select(b => Math.Max(b.Cleared, b.OpponentCleared ?? 0)).DefaultIfEmpty().Max());
        VisionPlacedRows.ItemsSource = bins.Select(b => new VisionBarRow(b.Label, b.Placed, b.OpponentPlaced, placedMax)).ToArray();
        VisionClearedRows.ItemsSource = bins.Select(b => new VisionBarRow(b.Label, b.Cleared, b.OpponentCleared, clearedMax)).ToArray();
        VisionSummary.Text = $"{bins.Sum(b => b.Placed)} placed · {bins.Sum(b => b.Cleared)} cleared · recorded ward events";
        string Pair(int placed, int cleared) => $"{placed} placed / {cleared} cleared";
        VisionObjectives.ItemsSource = VisionReview.Objectives(match, player, opponent, _timeline).Select(e => new VisionObjectiveRow(e,
            e.Clock + " · " + ObjectiveName(e.Objective) + (e.Team == 100 ? " · Blue team" : e.Team == 200 ? " · Red team" : ""),
            e.Window + " · " + player.Champion + ": " + Pair(e.Placed, e.Cleared) + (opponent == null ? "" : " · " + opponent.Champion + ": " + Pair(e.OpponentPlaced!.Value, e.OpponentCleared!.Value)),
            e.Team == 100 ? "#5AC1F4" : e.Team == 200 ? "#F2A585" : "#A7B7CA")).ToArray();
        VisionObjectiveEmpty.Visibility = VisionObjectives.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string ObjectiveName(string code) => code.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() switch
    {
        "DRAGON" => "Dragon", "BARON_NASHOR" => "Baron", "RIFTHERALD" => "Rift Herald", "HORDE" => "Void Grub", "ATAKHAN" => "Atakhan", _ => "Epic monster"
    };

    private void VisionObjective_Click(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.Button)sender).Tag is VisionObjective objective)
            ShowMomentContext(new ReviewMoment(objective.Seconds, "Vision before " + ObjectiveName(objective.Objective), "Recorded ward activity before this takedown")
            { StartSeconds = objective.WindowStart, EndSeconds = objective.Seconds, Kind = "Vision" }, true);
    }
}
