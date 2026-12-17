using System;
using Microsoft.Win32;

namespace WinTweaker.Services
{
    /// <summary>
    /// Returns Windows version info from registry (HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion).
    /// Uses Build number >= 22000 for Windows 11. No external libraries; includes caching.
    /// </summary>
    public static class WindowsVersionService
    {
        private const string NtCurrentVersionPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        private const int Windows11BuildThreshold = 22000;

        private static WindowsInfo? _cached;
        private static readonly object _lock = new object();

        /// <summary>
        /// Gets Windows info (cached). Reads from registry once per process; fallback if registry unavailable.
        /// </summary>
        public static WindowsInfo GetWindowsInfo()
        {
            if (_cached != null)
                return _cached;
            lock (_lock)
            {
                if (_cached != null)
                    return _cached;
                _cached = ReadFromRegistry();
                return _cached;
            }
        }

        /// <summary>Clears cache (e.g. for tests or refresh).</summary>
        public static void ClearCache()
        {
            lock (_lock)
                _cached = null;
        }

        private static WindowsInfo ReadFromRegistry()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(NtCurrentVersionPath, false);
                if (key == null)
                    return CreateFallback();

                var currentBuild = key.GetValue("CurrentBuild") as string;
                var currentBuildNumber = key.GetValue("CurrentBuildNumber") as string;
                var buildStr = !string.IsNullOrEmpty(currentBuild) ? currentBuild : currentBuildNumber;
                var build = ParseInt(buildStr);
                var ubr = ParseInt(key.GetValue("UBR")?.ToString());
                var productName = key.GetValue("ProductName") as string;
                var displayVersion = key.GetValue("DisplayVersion") as string;
                var releaseId = key.GetValue("ReleaseId") as string;
                var editionId = key.GetValue("EditionID") as string;

                if (build <= 0)
                    return CreateFallback();

                var version = ubr > 0 ? $"10.0.{build}.{ubr}" : $"10.0.{build}";
                var isWin11 = build >= Windows11BuildThreshold;

                var displayProductName = string.IsNullOrWhiteSpace(productName) ? (isWin11 ? "Windows 11" : "Windows 10") : productName.Trim();
                if (isWin11 && displayProductName.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                    displayProductName = "Windows 11" + displayProductName.Substring(10);

                return new WindowsInfo
                {
                    ProductName = displayProductName,
                    Version = version,
                    Build = build,
                    UBR = ubr > 0 ? ubr : null,
                    DisplayVersion = string.IsNullOrWhiteSpace(displayVersion) ? null : displayVersion.Trim(),
                    ReleaseId = string.IsNullOrWhiteSpace(releaseId) ? null : releaseId.Trim(),
                    EditionID = string.IsNullOrWhiteSpace(editionId) ? null : editionId.Trim(),
                    IsWindows11 = isWin11
                };
            }
            catch
            {
                return CreateFallback();
            }
        }

        private static WindowsInfo CreateFallback()
        {
            return new WindowsInfo
            {
                ProductName = "Windows",
                Version = "Unknown",
                Build = 0,
                UBR = null,
                DisplayVersion = null,
                ReleaseId = null,
                EditionID = null,
                IsWindows11 = false
            };
        }

        private static int ParseInt(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return 0;
            return int.TryParse(value.Trim(), out var n) ? n : 0;
        }
    }

    /// <summary>
    /// Windows version info from registry (CurrentVersion). IsWindows11 when Build >= 22000.
    /// </summary>
    public sealed class WindowsInfo
    {
        public string ProductName { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public int Build { get; set; }
        public int? UBR { get; set; }
        public string? DisplayVersion { get; set; }
        public string? ReleaseId { get; set; }
        public string? EditionID { get; set; }
        public bool IsWindows11 { get; set; }
    }
}
