using System.Collections.Generic;

namespace RiotAutoLogin.Models;

public enum StartupMode { Disabled, WindowsSignIn, RiotClient }
public sealed record StartupModeOption(StartupMode Key, string Name);
public static class StartupModes
{
    public static IReadOnlyList<StartupModeOption> Options { get; } = new[]
    {
        new StartupModeOption(StartupMode.Disabled, "Off"),
        new StartupModeOption(StartupMode.WindowsSignIn, "Windows sign-in"),
        new StartupModeOption(StartupMode.RiotClient, "Riot Client")
    };
}
