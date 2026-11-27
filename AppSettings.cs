using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace GlassIsland
{
    public sealed class AppSettings
    {
        public int SchemaVersion { get; set; } = 2;

        // Island geometry & position
        public double CompactWidth { get; set; } = 130;
        public double ExpandedWidth { get; set; } = 350;
        public double ExpandedHeight { get; set; } = 165;
        public double TopMargin { get; set; } = 12;
        public int GlassOpacity { get; set; } = 220;
        public string Position { get; set; } = "Center";
        public int TargetMonitorIndex { get; set; } = 0;

        // Interaction & motion
        public bool ExpandOnHover { get; set; } = true;
        public bool ReducedMotion { get; set; }
        public bool ReduceEffects { get; set; }
        public double AnimationSpeed { get; set; } = 1;
        public bool ShowIdleEyes { get; set; } = true;
        public bool ShowWelcomeNote { get; set; } = true;
        public string WelcomeMessage { get; set; } = "Welcome back, ichigoo";

        // Media & visualizer
        public bool ShowTrackNotifications { get; set; } = true;
        public bool ShowPlaybackFeedback { get; set; } = true;
        public string AccentTheme { get; set; } = "Dark";
        public string MediaBackgroundMode { get; set; } = "Off";
        public string MediaCaptureToken { get; set; } = "";

        // Performance & battery saver
        public string BatterySaverMode { get; set; } = "Auto"; // "Auto", "On", "Off"
        public bool DebugStatsLog { get; set; } = false;

        // Power & battery alerts
        public bool PowerBannerEnabled { get; set; } = true;
        public int LowBatteryThreshold { get; set; } = 20;
        public int CriticalBatteryThreshold { get; set; } = 10;
        public bool ChargeLimitReminderEnabled { get; set; } = false;
        public int ChargeLimitPercent { get; set; } = 80;
        public bool PlayPowerSounds { get; set; } = false;
        public bool CriticalOverFullscreen { get; set; } = true;

        // Notifications & DND
        public bool AppNotificationsEnabled { get; set; } = true;
        public int NotificationDurationSeconds { get; set; } = 3;
        public List<string> MutedNotificationApps { get; set; } = new List<string>();
        public bool DoNotDisturb { get; set; } = false;
        public bool HideOnFullscreen { get; set; } = true;
        public bool AutoHideWhenAppActive { get; set; } = true;

        // System, launcher & hotkeys
        public bool LaunchAtSignIn { get; set; }
        public List<string> PinnedApps { get; set; } = new List<string>();
        public string HotkeyToggleIsland { get; set; } = "Win+Alt+I";
        public string HotkeyToggleDnd { get; set; } = "Win+Alt+D";

        public AppSettings Copy()
            => new AppSettings
            {
                SchemaVersion = SchemaVersion,
                CompactWidth = CompactWidth,
                ExpandedWidth = ExpandedWidth,
                ExpandedHeight = ExpandedHeight,
                TopMargin = TopMargin,
                GlassOpacity = GlassOpacity,
                Position = Position,
                TargetMonitorIndex = TargetMonitorIndex,
                ExpandOnHover = ExpandOnHover,
                ReducedMotion = ReducedMotion,
                ReduceEffects = ReduceEffects,
                AnimationSpeed = AnimationSpeed,
                ShowIdleEyes = ShowIdleEyes,
                ShowWelcomeNote = ShowWelcomeNote,
                WelcomeMessage = WelcomeMessage,
                ShowTrackNotifications = ShowTrackNotifications,
                ShowPlaybackFeedback = ShowPlaybackFeedback,
                AccentTheme = AccentTheme,
                MediaBackgroundMode = MediaBackgroundMode,
                MediaCaptureToken = MediaCaptureToken,
                BatterySaverMode = BatterySaverMode,
                DebugStatsLog = DebugStatsLog,
                PowerBannerEnabled = PowerBannerEnabled,
                LowBatteryThreshold = LowBatteryThreshold,
                CriticalBatteryThreshold = CriticalBatteryThreshold,
                ChargeLimitReminderEnabled = ChargeLimitReminderEnabled,
                ChargeLimitPercent = ChargeLimitPercent,
                PlayPowerSounds = PlayPowerSounds,
                CriticalOverFullscreen = CriticalOverFullscreen,
                AppNotificationsEnabled = AppNotificationsEnabled,
                NotificationDurationSeconds = NotificationDurationSeconds,
                MutedNotificationApps = new List<string>(MutedNotificationApps ?? new List<string>()),
                DoNotDisturb = DoNotDisturb,
                HideOnFullscreen = HideOnFullscreen,
                AutoHideWhenAppActive = AutoHideWhenAppActive,
                LaunchAtSignIn = LaunchAtSignIn,
                PinnedApps = new List<string>(PinnedApps ?? new List<string>()),
                HotkeyToggleIsland = HotkeyToggleIsland,
                HotkeyToggleDnd = HotkeyToggleDnd
            };

        public void Normalize()
        {
            CompactWidth = Math.Clamp(CompactWidth, 130, 240);
            ExpandedWidth = Math.Clamp(ExpandedWidth, 350, 520);
            ExpandedHeight = Math.Clamp(ExpandedHeight, 150, 240);
            TopMargin = Math.Clamp(TopMargin, 0, 80);
            GlassOpacity = Math.Clamp(GlassOpacity, 100, 220);
            NotificationDurationSeconds = Math.Clamp(NotificationDurationSeconds, 2, 10);
            LowBatteryThreshold = Math.Clamp(LowBatteryThreshold, 15, 30);
            CriticalBatteryThreshold = Math.Clamp(CriticalBatteryThreshold, 5, 15);
            ChargeLimitPercent = Math.Clamp(ChargeLimitPercent, 50, 95);

            if (Position != "Left" && Position != "Right")
                Position = "Center";
            if (AccentTheme != "Ocean" && AccentTheme != "Violet" &&
                AccentTheme != "Rose" && AccentTheme != "Emerald" && AccentTheme != "Artwork")
                AccentTheme = "Dark";
            if (MediaBackgroundMode != "Off" && MediaBackgroundMode != "RealVideo")
                MediaBackgroundMode = "AnimatedThumbnail";
            if (BatterySaverMode != "On" && BatterySaverMode != "Off")
                BatterySaverMode = "Auto";

            if (string.IsNullOrWhiteSpace(MediaCaptureToken) || MediaCaptureToken.Length < 64)
                MediaCaptureToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

            WelcomeMessage = string.IsNullOrWhiteSpace(WelcomeMessage)
                ? "Welcome back"
                : WelcomeMessage.Trim();
            if (WelcomeMessage.Length > 48)
                WelcomeMessage = WelcomeMessage.Substring(0, 48);

            AnimationSpeed = Math.Clamp(AnimationSpeed, 0.5, 2);
            MutedNotificationApps = (MutedNotificationApps ?? new List<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(64)
                .ToList();
            PinnedApps = (PinnedApps ?? new List<string>())
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .ToList();
        }
    }

    internal static class SettingsStore
    {
        static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GlassIsland",
            "settings.json");
        static Exception _loadFailure;

        public static Exception LoadFailure => _loadFailure;

        public static AppSettings Load()
        {
            _loadFailure = null;
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            try
            {
                string json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings == null)
                    return new AppSettings();

                // Schema migration logic
                if (settings.SchemaVersion < 3)
                {
                    settings.SchemaVersion = 3;
                    settings.AutoHideWhenAppActive = true;
                    Save(settings, allowRepair: true);
                }

                settings.Normalize();
                return settings;
            }
            catch (Exception ex)
            {
                _loadFailure = ex;
                Debug.WriteLine($"Loading Glass Island settings failed; preserving the existing file: {ex}");
                return new AppSettings();
            }
        }

        public static void Save(AppSettings settings, bool allowRepair = false)
        {
            if (_loadFailure != null && !allowRepair)
                throw new InvalidOperationException(
                    "The existing settings file could not be loaded. It has been preserved; explicitly save preferences to replace it.",
                    _loadFailure);

            string directory = Path.GetDirectoryName(SettingsPath);
            if (directory == null)
                throw new IOException("The settings folder could not be determined.");

            Directory.CreateDirectory(directory);
            string temporaryPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
                File.Move(temporaryPath, SettingsPath, overwrite: true);
                _loadFailure = null;
            }
            catch
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
                throw;
            }
        }
    }
}
