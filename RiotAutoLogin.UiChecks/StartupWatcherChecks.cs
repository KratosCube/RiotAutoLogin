using Microsoft.Win32;
using RiotAutoLogin.Models;
using RiotAutoLogin.Services;
using System.Diagnostics;
using System.IO;

internal static class StartupWatcherChecks
{
    private const string TestIdVariable = "RIOT_STARTUP_CHECK_ID";
    private const string TestCounterVariable = "RIOT_STARTUP_CHECK_COUNTER";

    internal static bool RunTargetStub()
    {
        if (!Path.GetFileName(Environment.ProcessPath ?? "").StartsWith("RiotAutoLogin Startup Target", StringComparison.Ordinal)) return false;
        string? id = Environment.GetEnvironmentVariable(TestIdVariable), counter = Environment.GetEnvironmentVariable(TestCounterVariable);
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(counter)) throw new Exception("The startup target fixture has no isolated identity.");
        using var instance = new Mutex(true, @"Local\RiotAutoLogin.App." + id, out bool created);
        if (!created) return true;
        for (int attempt = 0; ; attempt++)
        {
            try { File.AppendAllText(counter, Environment.ProcessId + Environment.NewLine); break; }
            catch (IOException) when (attempt < 20) { Thread.Sleep(50); }
        }
        Thread.Sleep(Timeout.Infinite);
        return true;
    }

    internal static async Task RunAsync()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        if (RiotLocalSession.AnyClientOpen()) throw new Exception("Startup checks need the isolated runner without Riot clients.");
        string id = "RiotStartupCheck-" + Guid.NewGuid().ToString("N"), own = Environment.ProcessPath!;
        string folder = Path.GetDirectoryName(own)!, directory = Path.Combine(Path.GetTempPath(), id);
        Directory.CreateDirectory(directory);
        string target = Path.Combine(folder, "RiotAutoLogin Startup Target (Ž) & %.exe");
        string moved = Path.Combine(folder, "RiotAutoLogin Startup Target moved (Ž) & %.exe");
        string riotPath = Path.Combine(folder, "RiotClientUx.exe");
        string servicePath = Path.Combine(folder, "RiotClientServices.exe");
        string counter = Path.Combine(directory, "launched.txt");
        var registration = new StartupRegistration(id, id, target, Path.Combine(directory, "Startup"));
        var children = new List<Process>();
        var createdFiles = new List<string>();
        string? previousId = Environment.GetEnvironmentVariable(TestIdVariable), previousCounter = Environment.GetEnvironmentVariable(TestCounterVariable);
        void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
        int Launches()
        {
            try { return File.Exists(counter) ? File.ReadAllLines(counter).Length : 0; }
            catch (IOException) { return -1; } // The target may still be appending its first line.
        }
        try
        {
            foreach (string path in new[] { target, moved, riotPath, servicePath })
            {
                if (File.Exists(path)) throw new Exception("Refusing to replace an existing startup fixture: " + path);
                File.Copy(own, path); createdFiles.Add(path);
            }
            Environment.SetEnvironmentVariable(TestIdVariable, id);
            Environment.SetEnvironmentVariable(TestCounterVariable, counter);
            Check(registration.ReadMode() == StartupMode.Disabled, "New installations must default to manual startup.");

            // A legacy Run entry still selects Windows startup even before a settings migration.
            using (var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) run.SetValue(id, $"\"{target}\"");
            Check(registration.ReadMode() == StartupMode.WindowsSignIn, "The existing Windows startup opt-in was lost.");
            registration.SetMode(StartupMode.Disabled);
            var service = await Client(servicePath);
            registration.SetMode(StartupMode.RiotClient);
            Check(registration.ReadMode() == StartupMode.RiotClient, "Riot Client mode was not registered.");
            registration.StopWatcher();
            Check(registration.ReadMode() == StartupMode.RiotClient, "A temporary preview handoff must preserve the startup preference.");
            registration.RefreshWatcherIfNeeded();
            using (var resumed = Mutex.OpenExisting(registration.WatcherMutex)) { }

            await Task.Delay(3000);
            Check(Launches() == 0, "An existing background Riot service must not launch the app at sign-in.");
            string watcher = registration.InstallWatcher();
            using (var duplicate = Start(watcher, id))
            {
                await duplicate.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Check(duplicate.ExitCode == 0, "A duplicate watcher did not exit cleanly.");
            }
            using (var running = Mutex.OpenExisting(registration.WatcherMutex)) { }
            var riot = await Client(riotPath);
            await Until(() => Launches() == 1, "Starting Riot Client did not open the app.");
            await Task.Delay(3000);
            Check(Launches() == 1, "The watcher launched duplicate applications.");
            var app = Process.GetProcessById(int.Parse(File.ReadAllLines(counter)[0])); children.Add(app);
            app.Kill(); await app.WaitForExitAsync();
            await Task.Delay(3000);
            Check(Launches() == 1, "Closing the app while Riot is running must keep it closed.");
            riot.Kill(); await riot.WaitForExitAsync(); await Task.Delay(2500);
            riot = await Client(riotPath);
            await Until(() => Launches() == 2, "Reopening Riot Client UI while its service remains running must open the app again.");
            using (var second = Process.GetProcessById(int.Parse(File.ReadAllLines(counter)[1])))
            {
                children.Add(Process.GetProcessById(second.Id));
                var rebound = new StartupRegistration(id, id, moved, Path.Combine(directory, "Startup"));
                rebound.Rebind();
                using var settings = Registry.CurrentUser.OpenSubKey(registration.ConfigurationKey);
                Check(settings?.GetValue("ApplicationPath")?.ToString() == moved && rebound.ReadMode() == StartupMode.RiotClient,
                    "An update or setup migration changed Riot Client mode or retained the old path.");
                await Task.Delay(2500);
                Check(Launches() == 2, "Rebinding created another app despite an existing instance.");
                rebound.SetMode(StartupMode.WindowsSignIn);
                Check(!second.HasExited && rebound.ReadMode() == StartupMode.WindowsSignIn, "Switching startup mode must not close the running app.");
                Check(!Mutex.TryOpenExisting(registration.WatcherMutex, out var stopped), "The watcher was left running in Windows mode.");
                stopped?.Dispose();
                rebound.SetMode(StartupMode.Disabled);
                Check(rebound.ReadMode() == StartupMode.Disabled, "Disabling automatic startup left an active Run entry.");
            }
            riot.Kill(); await riot.WaitForExitAsync(); await Task.Delay(2500);
            riot = await Client(riotPath); await Task.Delay(3000);
            Check(Launches() == 2, "A disabled watcher still opened the app.");
            Console.WriteLine("Native startup watcher checks passed: first-run/legacy modes, background service, Riot launch/reopen, no duplicate UI, close behavior, path migration and immediate disable.");
        }
        finally
        {
            registration.SetMode(StartupMode.Disabled);
            foreach (var child in children)
            {
                try { if (!child.HasExited) child.Kill(); await child.WaitForExitAsync(); }
                finally { child.Dispose(); }
            }
            Environment.SetEnvironmentVariable(TestIdVariable, previousId);
            Environment.SetEnvironmentVariable(TestCounterVariable, previousCounter);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\" + id, throwOnMissingSubKey: false);
            foreach (string path in createdFiles)
                for (int attempt = 0; ; attempt++)
                {
                    try { File.Delete(path); break; }
                    catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 25) { await Task.Delay(200); }
                }
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Delete(directory, recursive: true); break; }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 25) { await Task.Delay(200); }
            }
        }
        Process Start(string path, params string[] arguments)
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = false };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            return Process.Start(start)!;
        }
        async Task<Process> Client(string path)
        {
            string ready = Path.Combine(directory, Guid.NewGuid() + ".ready");
            var process = Start(path, "--client-stub", ready); children.Add(process);
            await Until(() => File.Exists(ready), "A disposable Riot process could not start.");
            return process;
        }
    }
    private static async Task Until(Func<bool> complete, string failure)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!complete())
        {
            if (timeout.IsCancellationRequested) throw new Exception(failure);
            await Task.Delay(100);
        }
    }
}
