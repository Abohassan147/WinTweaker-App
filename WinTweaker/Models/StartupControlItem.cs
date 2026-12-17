using System;

namespace WinTweaker.Models
{
    public class StartupControlItem
    {
        // Stable identifier for the item (location + key/path).
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
        public string CommandOrPath { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty; // e.g. "HKCU Run", "User Startup Folder"

        public bool IsCurrentUser { get; set; }
        public bool CanDisable { get; set; }
        public bool IsEnabled { get; set; } = true;

        public StartupItemCategory Category { get; set; } = StartupItemCategory.Unknown;
        public string Recommendation { get; set; } = string.Empty; // e.g. "Keep Enabled", "Optional"
        public string Reason { get; set; } = string.Empty;

        // Key used in WinTweaker backup store (e.g. registry value name or file name).
        public string BackupKey { get; set; } = string.Empty;

        // Original logical location, e.g. "HKCU Run", "HKLM Run", "User Startup Folder", "Common Startup Folder".
        public string OriginalLocation { get; set; } = string.Empty;

        // Additional metadata for future UI phases (not used directly in 6.1 logic).
        public bool WasDisabledByWinTweaker { get; set; }

        // Registry metadata (when applicable).
        public string? RegistryHive { get; set; }
        public string? RegistryPath { get; set; }
        public string? RegistryValueName { get; set; }

        // Folder metadata (when applicable).
        public string? FolderPath { get; set; }
        public string? FilePath { get; set; }
    }
}

