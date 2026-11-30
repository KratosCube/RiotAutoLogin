using RiotAutoLogin.Services;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace RiotAutoLogin;

public partial class MainWindow
{
    private CancellationTokenSource? _previewSwitch;
    private void InitializePreviewUi()
    {
        bool dev = BuildChannel.IsDevelopment;
        btnSwitchPreview.Content = dev ? "Update developer preview" : "Download and switch to dev";
        chkCopyPreviewProfile.Visibility = dev ? Visibility.Collapsed : Visibility.Visible;
        btnReturnStable.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
        txtPreviewHint.Text = dev ? "Developer profile. Return to the stable app at any time; its installation and data are separate."
            : "Try the analytics redesign. The dev app is installed separately. Existing developer data is kept; switching closes this app before opening the other build.";
        if (PreviewService.TakeFailure() is { } failure) txtPreviewStatus.Text = "The previous switch failed: " + failure;
    }
    private async void btnSwitchPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_previewSwitch != null) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        _previewSwitch = source; SetPreviewBusy(true);
        try
        {
            var progress = new Progress<string>(message => txtPreviewStatus.Text = message);
            string exe = await PreviewService.PrepareAsync(chkCopyPreviewProfile.IsChecked == true, progress, source.Token);
            txtPreviewStatus.Text = "Ready. Switching apps…";
            await SwitchBuildAsync(exe, source.Token);
        }
        catch (OperationCanceledException) { txtPreviewStatus.Text = "Switch canceled. Your current app is still running."; }
        catch (Exception ex) { txtPreviewStatus.Text = "Could not switch builds: " + ex.Message; }
        finally { _previewSwitch = null; SetPreviewBusy(false); }
    }
    private async void btnReturnStable_Click(object sender, RoutedEventArgs e)
    {
        if (_previewSwitch != null) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        _previewSwitch = source; SetPreviewBusy(true);
        try
        {
            var state = PreviewService.ReadState();
            if (!File.Exists(state.StablePath))
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "Select your stable Riot Auto Login app", Filter = "Windows application (*.exe)|*.exe", CheckFileExists = true };
                if (picker.ShowDialog(this) != true) return;
                state.StablePath = picker.FileName;
            }
            txtPreviewStatus.Text = "Validating the stable app…";
            await PreviewService.ValidateChannelAsync(state.StablePath, false, source.Token);
            PreviewService.SaveState(state);
            await SwitchBuildAsync(state.StablePath, source.Token);
        }
        catch (OperationCanceledException) { txtPreviewStatus.Text = "Switch canceled. The developer app is still running."; }
        catch (Exception ex) { txtPreviewStatus.Text = "Could not return to stable: " + ex.Message; }
        finally { _previewSwitch = null; SetPreviewBusy(false); }
    }
    private void btnCancelPreview_Click(object sender, RoutedEventArgs e) => _previewSwitch?.Cancel();
    private void SetPreviewBusy(bool busy)
    {
        btnSwitchPreview.IsEnabled = btnReturnStable.IsEnabled = chkCopyPreviewProfile.IsEnabled = !busy;
        btnCancelPreview.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
    private async Task SwitchBuildAsync(string target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var current = Process.GetCurrentProcess();
        try
        {
            await Task.Run(StartupManager.PauseWatcherForSwitch, token);
            await PreviewHandoff.StartAsync(target, current.Id, current.StartTime.ToUniversalTime().Ticks,
                Environment.ProcessPath ?? throw new IOException("The current app path is unavailable."), PreviewService.DirectoryPath, token);
        }
        catch
        {
            // A canceled/failed handoff must restore the current channel's opted-in watcher.
            StartupManager.RefreshWatcherIfNeeded();
            throw;
        }
        // Once the helper is ready, complete the handoff even if cancellation arrives: it must not wait on a UI left running.
        ExitApplication();
    }
}
