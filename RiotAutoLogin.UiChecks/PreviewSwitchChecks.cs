using RiotAutoLogin.Services;
using System.Diagnostics;
using System.IO;

internal static class PreviewSwitchChecks
{
    internal static bool RunTarget()
    {
        if (!Path.GetFileName(Environment.ProcessPath ?? "").StartsWith("Riot Preview Switch Target", StringComparison.Ordinal)) return false;
        string path = Environment.GetEnvironmentVariable("RAL_SWITCH_TEST_MARKER") ?? throw new Exception("Missing handoff fixture marker.");
        File.WriteAllText(path, "started"); return true;
    }
    internal static async Task RunAsync()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string folder = Path.GetDirectoryName(Environment.ProcessPath!)!, target = Path.Combine(folder, "Riot Preview Switch Target Ž & %.exe");
        string directory = Path.Combine(Path.GetTempPath(), "preview-switch-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        string ready = Path.Combine(directory, "previous.ready"), marker = Path.Combine(directory, "launched.txt");
        if (File.Exists(target)) throw new Exception("Refusing to overwrite an existing handoff fixture.");
        File.Copy(Environment.ProcessPath!, target);
        string? previousMarker = Environment.GetEnvironmentVariable("RAL_SWITCH_TEST_MARKER");
        Process? previous = null;
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false }; start.ArgumentList.Add("--client-stub"); start.ArgumentList.Add(ready);
            previous = Process.Start(start)!;
            for (int i = 0; !File.Exists(ready); i++) { if (i > 100) throw new Exception("Handoff previous-process fixture did not start."); await Task.Delay(50); }
            string app = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!, "RiotAutoLogin", "bin", "Release", "net8.0-windows", "RiotAutoLogin.exe");
            await PreviewService.ValidateChannelAsync(app, false, default);
            try { await PreviewService.ValidateChannelAsync(app, true, default); throw new Exception("A stable app was accepted as an isolated developer build."); }
            catch (InvalidDataException) { }
            Environment.SetEnvironmentVariable("RAL_SWITCH_TEST_MARKER", marker);
            await PreviewHandoff.StartAsync(target, previous.Id, previous.StartTime.ToUniversalTime().Ticks, target, directory, default);
            await Task.Delay(400);
            if (File.Exists(marker)) throw new Exception("The target started before the previous app exited.");
            previous.Kill(); await previous.WaitForExitAsync();
            for (int i = 0; !File.Exists(marker); i++) { if (i > 200) throw new Exception("The target did not start after the previous app exited."); await Task.Delay(50); }
            if (File.Exists(Path.Combine(directory, "last-switch-failure.txt"))) throw new Exception("The handoff reported a failure.");
            Console.WriteLine("Preview handoff checks passed: helper readiness, paths with spaces/Unicode/metacharacters and wait-before-launch.");
        }
        finally
        {
            if (previous != null) { if (!previous.HasExited) { previous.Kill(); await previous.WaitForExitAsync(); } previous.Dispose(); }
            Environment.SetEnvironmentVariable("RAL_SWITCH_TEST_MARKER", previousMarker);
            for (int i = 0; ; i++) { try { File.Delete(target); break; } catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && i < 50) { await Task.Delay(100); } }
            Directory.Delete(directory, true);
        }
    }
}
