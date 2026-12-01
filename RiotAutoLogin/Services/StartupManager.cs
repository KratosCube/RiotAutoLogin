using RiotAutoLogin.Models;
using System;
using System.Diagnostics;
using System.IO;

namespace RiotAutoLogin.Services;

public static class StartupManager
{
    private static readonly StartupRegistration Registration = new(BuildChannel.DataDirectoryName,
        "RiotAutoLogin" + BuildChannel.StartupSuffix, Environment.ProcessPath ?? "",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), BuildChannel.DataDirectoryName, "Startup"));
    public static string InstanceMutexName => Registration.AppMutex;
    public static string? LastError { get; private set; }

    public static StartupMode CurrentMode
    {
        get
        {
            try { LastError = null; return Registration.ReadMode(); }
            catch (Exception ex) { LastError = ex.Message; return StartupMode.Disabled; }
        }
    }

    public static bool TrySetMode(StartupMode mode)
    {
        try { Registration.SetMode(mode); LastError = null; return true; }
        catch (Exception ex) { LastError = ex.Message; Debug.WriteLine($"Startup settings: {ex.Message}"); return false; }
    }

    internal static void PauseWatcherForSwitch() => Registration.StopWatcher();

    public static bool IsRegisteredForStartup() => CurrentMode != StartupMode.Disabled;
    public static bool AddToStartup() => TrySetMode(StartupMode.WindowsSignIn);
    public static bool RemoveFromStartup() => TrySetMode(StartupMode.Disabled);
    public static void RebindExistingStartup()
    {
        try { Registration.Rebind(); }
        catch (Exception ex) { LastError = ex.Message; Debug.WriteLine($"Startup migration: {ex.Message}"); }
    }
    public static void RefreshWatcherIfNeeded()
    {
        try { Registration.RefreshWatcherIfNeeded(); }
        catch (Exception ex) { LastError = ex.Message; Debug.WriteLine($"Startup watcher: {ex.Message}"); }
    }
}
