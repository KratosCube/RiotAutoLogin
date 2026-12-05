using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RiotAutoLogin;

public partial class MainWindow
{
    private void InitializeQuickLoginLayoutPreview() =>
        quickLoginLayoutPreview.Visibility = BuildChannel.IsDevelopment ? Visibility.Visible : Visibility.Collapsed;

    private void QuickLoginPreviewCount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (icLoginAccounts == null || lbLoginAccounts == null) return;
        ApplyQuickLoginLayoutPreview();
        svQuickLogin.ScrollToTop();
    }

    internal void ApplyQuickLoginLayoutPreview()
    {
        if (!BuildChannel.IsDevelopment) return;
        // The authoritative lists, credentials, popup and totals retain every account.
        // This is a per-window presentation choice, never written to account/settings files.
        var all = lbLoginAccounts.Items.Cast<Account>().ToArray();
        int limit = quickLoginPreviewCount.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int count) && count is >= 1 and <= 3 ? count : 0;
        var shown = limit == 0 ? all : all.Take(limit).ToArray();
        if (!icLoginAccounts.Items.Cast<Account>().SequenceEqual(shown))
            icLoginAccounts.SetCurrentValue(ItemsControl.ItemsSourceProperty, shown);
        quickLoginPreviewHint.Text = limit == 0 ? "" : $"{shown.Length} of {all.Length} accounts";
    }
}
