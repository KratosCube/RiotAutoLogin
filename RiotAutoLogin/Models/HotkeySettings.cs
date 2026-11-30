using RiotAutoLogin.Services;

namespace RiotAutoLogin.Models
{
    public class HotkeySettings
    {
        public uint Modifier { get; set; } = GlobalHotkeyService.MOD_CONTROL | GlobalHotkeyService.MOD_ALT;
        public uint VirtualKey { get; set; } = GlobalHotkeyService.VK_L;
        public string DisplayName { get; set; } = "Ctrl + Alt + L";
        public bool RunOnStartup { get; set; } = false; // Compatibility with older settings files.
        public StartupMode StartupMode { get; set; } = StartupMode.Disabled;
        public RankedQueue SelectedStatsQueue { get; set; } = RankedQueue.SoloDuo;

        // New: persisted auto-accept preference
        public bool AutoAcceptEnabled { get; set; } = false;

        public bool GameStartAlertEnabled { get; set; } = false;
        public int GameStartAlertRepeatCount { get; set; } = 14;
        public string GameStartAlertSoundPath { get; set; } = string.Empty;
        public bool PickTurnAlertEnabled { get; set; } = false;
        public string PickTurnAlertSoundPath { get; set; } = string.Empty;
        public bool FlashSlotWarningEnabled { get; set; } = false;
        public string FlashSlotWarningSoundPath { get; set; } = string.Empty;
        public int PreferredFlashSlot { get; set; } = 2;
    }
}
