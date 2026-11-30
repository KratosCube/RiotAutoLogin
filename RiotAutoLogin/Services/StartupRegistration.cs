using Microsoft.Win32;
using RiotAutoLogin.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace RiotAutoLogin.Services;

internal sealed class StartupRegistration(string appId, string valueName, string applicationPath, string directory,
    string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    internal string ConfigurationKey => @"Software\" + appId + @"\Startup";
    internal string AppMutex => @"Local\RiotAutoLogin.App." + appId;
    internal string WatcherMutex => @"Local\RiotAutoLogin.Watcher." + appId;
    private string StopEvent => @"Local\RiotAutoLogin.WatcherStop." + appId;
    private string ReadyEvent => @"Local\RiotAutoLogin.WatcherReady." + appId;

    internal StartupMode ReadMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath);
        string command = key?.GetValue(valueName)?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(command)) return StartupMode.Disabled;
        string executable = ExtractExecutablePath(command);
        if (string.Equals(Path.GetDirectoryName(executable), directory, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(executable).StartsWith("RiotAutoLogin.Watcher-", StringComparison.OrdinalIgnoreCase))
            return StartupMode.RiotClient;
        // The existing Run value is the opt-in; preserve it when setup moves the app.
        return string.Equals(executable, applicationPath, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(executable).StartsWith("RiotAutoLogin", StringComparison.OrdinalIgnoreCase)
            ? StartupMode.WindowsSignIn : StartupMode.Disabled;
    }

    internal void SetMode(StartupMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (mode != StartupMode.Disabled && !File.Exists(applicationPath))
            throw new FileNotFoundException("The running application could not be found.", applicationPath);
        using var key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true)
            ?? throw new IOException("Windows startup settings could not be opened.");
        string? previousCommand = key.GetValue(valueName)?.ToString();
        StartupMode previousMode = ReadMode();
        using var configuration = Registry.CurrentUser.CreateSubKey(ConfigurationKey, writable: true)
            ?? throw new IOException("The startup preference could not be saved.");
        object? previousPath = configuration.GetValue("ApplicationPath"), previousPreference = configuration.GetValue("Mode");
        string? watcher = mode == StartupMode.RiotClient ? InstallWatcher() : null;
        try
        {
            StopWatcher();
            configuration.SetValue("ApplicationPath", applicationPath, RegistryValueKind.String);
            configuration.SetValue("Mode", (int)mode, RegistryValueKind.DWord);
            if (mode == StartupMode.Disabled) key.DeleteValue(valueName, throwOnMissingValue: false);
            else
            {
                string command = watcher == null ? $"\"{applicationPath}\"" : $"\"{watcher}\" \"{appId}\"";
                if (command.Length > 260) throw new IOException("The application path is too long for Windows startup. Move the app to a shorter path first.");
                if (watcher != null) StartWatcher(watcher);
                key.SetValue(valueName, command, RegistryValueKind.String);
            }
        }
        catch
        {
            // A failed switch must retain the user's previous startup choice.
            StopWatcher();
            if (previousPath == null) configuration.DeleteValue("ApplicationPath", false);
            else configuration.SetValue("ApplicationPath", previousPath, RegistryValueKind.String);
            if (previousPreference == null) configuration.DeleteValue("Mode", false);
            else configuration.SetValue("Mode", previousPreference, RegistryValueKind.DWord);
            if (previousCommand == null) key.DeleteValue(valueName, false);
            else key.SetValue(valueName, previousCommand, RegistryValueKind.String);
            if (previousMode == StartupMode.RiotClient && previousCommand != null)
                StartWatcher(ExtractExecutablePath(previousCommand));
            throw;
        }
    }

    internal void Rebind()
    {
        var mode = ReadMode();
        if (mode != StartupMode.Disabled) SetMode(mode);
    }

    internal void RefreshWatcherIfNeeded()
    {
        if (ReadMode() != StartupMode.RiotClient) return;
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath);
        using var configuration = Registry.CurrentUser.OpenSubKey(ConfigurationKey);
        string installed = ExtractExecutablePath(key?.GetValue(valueName)?.ToString() ?? "");
        if (configuration?.GetValue("Mode") is not int savedMode || savedMode != (int)StartupMode.RiotClient ||
            !string.Equals(configuration?.GetValue("ApplicationPath")?.ToString(), applicationPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(installed, WatcherPath(), StringComparison.OrdinalIgnoreCase) || !File.Exists(installed) || !WatcherIsRunning())
            SetMode(StartupMode.RiotClient);
    }

    private bool WatcherIsRunning()
    {
        if (!Mutex.TryOpenExisting(WatcherMutex, out var watcher)) return false;
        watcher.Dispose();
        return true;
    }

    private static byte[] WatcherBytes()
    {
        using var stream = typeof(StartupRegistration).Assembly.GetManifestResourceStream("RiotAutoLogin.StartupWatcher.exe")
            ?? throw new IOException("The startup watcher is missing from this build.");
        using var memory = new MemoryStream(); stream.CopyTo(memory); return memory.ToArray();
    }

    private string WatcherPath() => Path.Combine(directory,
        "RiotAutoLogin.Watcher-" + Convert.ToHexString(SHA256.HashData(WatcherBytes()))[..16] + ".exe");

    internal string InstallWatcher()
    {
        byte[] bytes = WatcherBytes();
        string path = WatcherPath();
        Directory.CreateDirectory(directory);
        if (File.Exists(path) && CryptographicOperations.FixedTimeEquals(SHA256.HashData(File.ReadAllBytes(path)), SHA256.HashData(bytes))) return path;
        string temporary = path + ".tmp";
        try { File.WriteAllBytes(temporary, bytes); File.Move(temporary, path, overwrite: true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return path;
    }

    private void StartWatcher(string path)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent);
        ready.Reset();
        var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory };
        start.ArgumentList.Add(appId);
        using var process = Process.Start(start) ?? throw new IOException("The Riot Client startup watcher could not be started.");
        if (!ready.WaitOne(TimeSpan.FromSeconds(5)) || process.HasExited)
        {
            StopWatcher();
            throw new IOException("The Riot Client startup watcher did not become ready. The previous startup setting has been kept.");
        }
    }

    internal void StopWatcher()
    {
        if (EventWaitHandle.TryOpenExisting(StopEvent, out var stop))
        { using (stop) stop.Set(); }
        try
        {
            using var mutex = Mutex.OpenExisting(WatcherMutex);
            bool acquired;
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(5)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("The existing startup watcher could not be stopped. Try again.");
            mutex.ReleaseMutex();
        }
        catch (WaitHandleCannotBeOpenedException) { }
    }

    internal static string ExtractExecutablePath(string command)
    {
        string value = command.Trim();
        if (value.StartsWith('"'))
        {
            int end = value.IndexOf('"', 1);
            return end > 1 ? value[1..end] : "";
        }
        int extension = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return extension >= 0 ? value[..(extension + 4)] : value;
    }
}
