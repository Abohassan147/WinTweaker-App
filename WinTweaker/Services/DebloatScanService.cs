using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    public class DebloatScanService
    {
        public IReadOnlyList<InstalledAppInfo> ScanInstalledApps()
        {
            var apps = new List<InstalledAppInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // HKCU\Software is not redirected, so one view is enough.
            ScanRegistryHive(
                RegistryHive.CurrentUser,
                RegistryView.Default,
                UninstallPath,
                "HKCU Uninstall",
                apps,
                seen);

            // HKLM: open the 64-bit and 32-bit views explicitly so the result does not depend on the
            // bitness of this process (and the same view is never read twice).
            if (Environment.Is64BitOperatingSystem)
            {
                ScanRegistryHive(
                    RegistryHive.LocalMachine,
                    RegistryView.Registry64,
                    UninstallPath,
                    "HKLM Uninstall",
                    apps,
                    seen);

                ScanRegistryHive(
                    RegistryHive.LocalMachine,
                    RegistryView.Registry32,
                    UninstallPath,
                    "HKLM Wow6432Node Uninstall",
                    apps,
                    seen);
            }
            else
            {
                ScanRegistryHive(
                    RegistryHive.LocalMachine,
                    RegistryView.Default,
                    UninstallPath,
                    "HKLM Uninstall",
                    apps,
                    seen);
            }

            return apps;
        }

        private const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        private static void ScanRegistryHive(
            RegistryHive hive,
            RegistryView view,
            string path,
            string sourceLabel,
            List<InstalledAppInfo> target,
            HashSet<string> seen)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                ScanRegistryKey(root, path, sourceLabel, target, seen);
            }
            catch
            {
                // Ignore hive-level failures and continue.
            }
        }

        private static void ScanRegistryKey(
            RegistryKey root,
            string path,
            string sourceLabel,
            List<InstalledAppInfo> target,
            HashSet<string> seen)
        {
            using var baseKey = root.OpenSubKey(path);
            if (baseKey is null)
            {
                return;
            }

            foreach (var subKeyName in baseKey.GetSubKeyNames())
            {
                try
                {
                    using var subKey = baseKey.OpenSubKey(subKeyName);
                    if (subKey is null)
                    {
                        continue;
                    }

                    var displayName = SafeGetString(subKey, "DisplayName");
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        continue;
                    }

                    var publisher = SafeGetString(subKey, "Publisher");
                    var version = SafeGetString(subKey, "DisplayVersion");
                    var installLocation = SafeGetString(subKey, "InstallLocation");
                    var uninstallString = SafeGetString(subKey, "UninstallString");

                    // The same product can be listed in more than one hive/view; report it once.
                    var identity = sourceLabel + "|" + subKeyName;
                    var product = displayName + "|" + version + "|" + uninstallString;
                    if (!seen.Add(identity) || !seen.Add(product))
                    {
                        continue;
                    }

                    var app = new InstalledAppInfo
                    {
                        Name = displayName,
                        Publisher = publisher,
                        Version = version,
                        InstallLocation = installLocation,
                        UninstallString = uninstallString,
                        Source = sourceLabel,
                        HasUninstallCommand = !string.IsNullOrWhiteSpace(uninstallString)
                    };

                    ClassifyApp(app);
                    target.Add(app);
                }
                catch
                {
                    // Skip individual entry failures safely.
                }
            }
        }

        private static string SafeGetString(RegistryKey key, string valueName)
        {
            try
            {
                return key.GetValue(valueName)?.ToString() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void ClassifyApp(InstalledAppInfo app)
        {
            var name = app.Name ?? string.Empty;
            var publisher = app.Publisher ?? string.Empty;

            // Microsoft / System
            if (ContainsAny(name, publisher, "microsoft", "windows", "xbox", "edge", "onedrive"))
            {
                app.Category = "Microsoft / System";
                app.Recommendation = "Review Carefully";
                app.Reason = "This app may be tied to Windows features or Microsoft services.";
                app.IsMicrosoft = true;
                return;
            }

            // Gaming / Communication
            if (ContainsAny(name, publisher,
                    "steam",
                    "epic",
                    "riot",
                    "ea",
                    "electronic arts",
                    "ubisoft",
                    "battle.net",
                    "battlenet",
                    "discord"))
            {
                app.Category = "Gaming / Communication";
                app.Recommendation = "Optional";
                app.Reason = "Usually not required for Windows itself. Keep only if you use it.";
                return;
            }

            // OEM / Vendor Tools
            if (ContainsAny(name, publisher,
                    "asus",
                    "asustek",
                    "rog",
                    "msi",
                    "micro-star",
                    "gigabyte",
                    "lenovo",
                    "hp",
                    "hewlett-packard",
                    "hewlett packard",
                    "dell",
                    "acer"))
            {
                app.Category = "OEM / Vendor Tools";
                app.Recommendation = "Review Carefully";
                app.Reason = "May provide device-specific features, updates, or hardware controls.";
                return;
            }

            // Media / Productivity
            if (ContainsAny(name, publisher,
                    "spotify",
                    "vlc",
                    "itunes",
                    "adobe"))
            {
                app.Category = "Media / Productivity";
                app.Recommendation = "Optional";
                app.Reason = "User app, not required for Windows startup or core system functions.";
                return;
            }

            // Default classification
            app.Category = "Other";
            app.Recommendation = "Review Carefully";
            app.Reason = "Unknown importance. Check before removing in a future phase.";
        }

        private static readonly ConcurrentDictionary<string, Regex> TokenRegexCache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whole-word match only: "ea" must not match "Realtek", "rog" must not match "Program", "hp" must not match "PHP".
        /// A token has to be delimited by a non-alphanumeric character (or string start/end) on both sides.
        /// </summary>
        private static bool ContainsAny(string name, string publisher, params string[] tokens)
        {
            foreach (var token in tokens)
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                var regex = TokenRegexCache.GetOrAdd(token, static t => new Regex(
                    @"(?<![\p{L}\p{N}])" + Regex.Escape(t) + @"(?![\p{L}\p{N}])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

                if (regex.IsMatch(name) || regex.IsMatch(publisher))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

