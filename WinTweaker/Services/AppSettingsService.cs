using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace WinTweaker.Services
{
    /// <summary>
    /// Persists app settings to %LocalAppData%\WinTweaker\settings.json
    /// </summary>
    public static class AppSettingsService
    {
        private const string SettingsFileName = "settings.json";
        private const string FolderName = "WinTweaker";

        public static AppSettings Load()
        {
            try
            {
                var path = GetSettingsPath();
                if (!File.Exists(path))
                    return new AppSettings();
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize(json, WinTweakerJsonContext.Default.AppSettings) ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        /// <summary>False on the very first start (no settings saved yet).</summary>
        public static bool Exists() => File.Exists(GetSettingsPath());

        public static void Save(AppSettings settings)
        {
            try
            {
                var folder = Path.GetDirectoryName(GetSettingsPath());
                if (!string.IsNullOrEmpty(folder))
                    Directory.CreateDirectory(folder);
                var json = JsonSerializer.Serialize(settings, WinTweakerJsonContext.Default.AppSettings);
                File.WriteAllText(GetSettingsPath(), json);
            }
            catch
            {
                // Best-effort
            }
        }

        private static string GetSettingsPath()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, FolderName, SettingsFileName);
        }

        /// <summary>Returns the folder path where settings and app data are stored (%LocalAppData%\WinTweaker).</summary>
        public static string GetAppDataFolder()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, FolderName);
        }
    }

    public sealed class AppSettings
    {
        public string Theme { get; set; } = "Default";
        /// <summary>Language culture: en-US, ar, he</summary>
        public string Language { get; set; } = "en-US";
        /// <summary>Font size: Small, Normal, Large</summary>
        public string FontSize { get; set; } = "Normal";
        /// <summary>If true, navigate to last opened page on startup.</summary>
        public bool RememberLastPage { get; set; } = false;
        /// <summary>Navigation tag of last page (e.g. Dashboard, Performance, Settings).</summary>
        public string? LastPageTag { get; set; }
        /// <summary>Require confirmation before dangerous actions (Debloat, end processes, etc.).</summary>
        public bool RequireConfirmation { get; set; } = true;
        /// <summary>Show success toasts after actions.</summary>
        public bool ShowSuccessToasts { get; set; } = true;
        /// <summary>Enable activity/tweak logging to file.</summary>
        public bool EnableActivityLog { get; set; } = true;
        /// <summary>Log retention in days; 0 = forever.</summary>
        public int LogRetentionDays { get; set; } = 30;
        /// <summary>When a tool launched from Tools Hub exits, automatically return to Tools Hub page.</summary>
        public bool AutoReturnAfterToolExit { get; set; } = true;
        /// <summary>Custom executable path per tool (ToolKey -> full exe path) when auto-detection fails.</summary>
        public Dictionary<string, string> CustomToolPaths { get; set; } = new Dictionary<string, string>();
    }
}
