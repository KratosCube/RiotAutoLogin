using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

internal static class PreviewHandoff
{
    internal static async Task StartAsync(string target, int previousPid, long previousStartTicks, string original,
        string directory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Switching builds requires Windows.");
        if (!File.Exists(target) || !File.Exists(original)) throw new FileNotFoundException("The selected application no longer exists.");
        Directory.CreateDirectory(directory);
        string script = Path.Combine(directory, "switch-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(script, Script);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = directory };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) start.ArgumentList.Add(arg);
        start.Environment["RAL_SWITCH_TARGET"] = Path.GetFullPath(target);
        start.Environment["RAL_SWITCH_ORIGINAL"] = Path.GetFullPath(original);
        start.Environment["RAL_SWITCH_PID"] = previousPid.ToString(CultureInfo.InvariantCulture);
        start.Environment["RAL_SWITCH_TICKS"] = previousStartTicks.ToString(CultureInfo.InvariantCulture);
        start.Environment["RAL_SWITCH_FAILURE"] = Path.Combine(directory, "last-switch-failure.txt");
        string ready = script + ".ready";
        start.Environment["RAL_SWITCH_READY"] = ready;
        using var process = Process.Start(start) ?? throw new IOException("The build switch helper could not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            while (!File.Exists(ready))
            {
                if (process.HasExited) throw new IOException("The build switch helper exited before the application closed.");
                await Task.Delay(50, timeout.Token);
            }
        }
        catch
        {
            if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
            throw;
        }
        finally { if (File.Exists(ready)) File.Delete(ready); if (process.HasExited && File.Exists(script)) File.Delete(script); }
    }
    private const string Script = """
        $ErrorActionPreference = 'Stop'
        $oldStillRunning = $false
        try {
            $previous = Get-Process -Id ([int]$env:RAL_SWITCH_PID) -ErrorAction SilentlyContinue
            [IO.File]::WriteAllText($env:RAL_SWITCH_READY, 'ready')
            if ($null -ne $previous -and $previous.StartTime.ToUniversalTime().Ticks -eq [long]$env:RAL_SWITCH_TICKS) {
                $oldStillRunning = $true
                if (!$previous.WaitForExit(60000)) { throw 'The previous app did not exit. Switch canceled.' }
                $oldStillRunning = $false
            }
            $target = $env:RAL_SWITCH_TARGET
            Start-Process -FilePath $target -WorkingDirectory (Split-Path -LiteralPath $target) | Out-Null
        } catch {
            [IO.File]::WriteAllText($env:RAL_SWITCH_FAILURE, $_.Exception.Message)
            if (!$oldStillRunning -and [IO.File]::Exists($env:RAL_SWITCH_ORIGINAL)) {
                try { Start-Process -FilePath $env:RAL_SWITCH_ORIGINAL -WorkingDirectory (Split-Path -LiteralPath $env:RAL_SWITCH_ORIGINAL) | Out-Null } catch { }
            }
            exit 1
        } finally {
            Remove-Item -LiteralPath $PSCommandPath -ErrorAction SilentlyContinue
        }
        """;
}
