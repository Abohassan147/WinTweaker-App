using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Launches overclock tools: either open URL in browser or find and run exe with URL fallback.
    /// </summary>
    public static class ToolLauncher
    {
        public static void Launch(OverclockToolDefinition tool)
        {
            if (tool == null)
                return;
            switch (tool.ActionType)
            {
                case OverclockToolActionType.OpenUrl:
                    OpenUrl(tool.Url);
                    break;
                case OverclockToolActionType.OpenExeIfInstalledElseUrl:
                    var exe = ResolveExe(tool.OptionalExeCandidates);
                    if (!string.IsNullOrEmpty(exe))
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = exe,
                                UseShellExecute = true
                            });
                            return;
                        }
                        catch
                        {
                            // Fall through to URL
                        }
                    }
                    OpenUrl(tool.Url);
                    break;
            }
        }

        /// <summary>
        /// Same as <see cref="Launch"/>, but the (potentially slow) registry/disk lookup of the executable runs on a
        /// worker thread so the UI thread is never blocked.
        /// </summary>
        public static Task LaunchAsync(OverclockToolDefinition tool)
        {
            if (tool == null)
                return Task.CompletedTask;

            return Task.Run(() =>
            {
                try
                {
                    Launch(tool);
                }
                catch
                {
                    // Launch is best-effort.
                }
            });
        }

        /// <summary>Runs <see cref="ResolveExe"/> on a worker thread.</summary>
        public static Task<string?> ResolveExeAsync(List<string>? candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return Task.FromResult<string?>(null);

            // Copy so later changes to the caller's list cannot race with the background lookup.
            var snapshot = new List<string>(candidates);
            return Task.Run(() =>
            {
                try
                {
                    return ResolveExe(snapshot);
                }
                catch
                {
                    return null;
                }
            });
        }

        public static void OpenUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
                // Ignore
            }
        }

        /// <summary>Tries to find an exe from candidates: App Paths, Uninstall keys, then common Program Files paths.</summary>
        public static string? ResolveExe(System.Collections.Generic.List<string>? candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return null;

            foreach (var candidate in candidates)
            {
                var name = Path.GetFileName(candidate);
                if (string.IsNullOrEmpty(name))
                    continue;

                // 1) App Paths
                var fromAppPaths = GetExeFromAppPaths(name);
                if (!string.IsNullOrEmpty(fromAppPaths))
                    return fromAppPaths;

                // 2) Uninstall keys (InstallLocation + DisplayName)
                var fromUninstall = GetExeFromUninstall(name);
                if (!string.IsNullOrEmpty(fromUninstall))
                    return fromUninstall;

                // 3) Common paths
                var fromPaths = FindExeInCommonPaths(name);
                if (!string.IsNullOrEmpty(fromPaths))
                    return fromPaths;
            }

            return null;
        }

        private static string? GetExeFromAppPaths(string exeName)
        {
            try
            {
                var keyPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}";
                using var key = Registry.LocalMachine.OpenSubKey(keyPath);
                var path = key?.GetValue(null) as string;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    return path;
                using var keyWow = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
                path = keyWow?.GetValue(null) as string;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    return path;
            }
            catch
            {
                // Ignore
            }
            return null;
        }

        private static string? GetExeFromUninstall(string exeName)
        {
            try
            {
                foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
                {
                    foreach (var uninstall in new[]
                    {
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*",
                        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*"
                    })
                    {
                        using var baseKey = root.OpenSubKey(uninstall.Replace(@"\*", ""));
                        if (baseKey == null)
                            continue;
                        foreach (var subName in baseKey.GetSubKeyNames())
                        {
                            try
                            {
                                using var sub = baseKey.OpenSubKey(subName);
                                var installLocation = sub?.GetValue("InstallLocation") as string;
                                var displayName = sub?.GetValue("DisplayName") as string;
                                if (string.IsNullOrEmpty(installLocation) || !Directory.Exists(installLocation))
                                    continue;
                                var path = Path.Combine(installLocation, exeName);
                                if (File.Exists(path))
                                    return path;
                                var dirInfo = new DirectoryInfo(installLocation);
                                var found = FindExeInDirectory(dirInfo, exeName);
                                if (!string.IsNullOrEmpty(found))
                                    return found;
                            }
                            catch
                            {
                                // Next subkey
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore
            }
            return null;
        }

        private static string? FindExeInDirectory(DirectoryInfo dir, string exeName, int depth = 0)
        {
            if (depth > 3)
                return null;
            try
            {
                var file = Path.Combine(dir.FullName, exeName);
                if (File.Exists(file))
                    return file;
                foreach (var sub in dir.GetDirectories())
                {
                    var inSub = FindExeInDirectory(sub, exeName, depth + 1);
                    if (!string.IsNullOrEmpty(inSub))
                        return inSub;
                }
            }
            catch
            {
                // Ignore
            }
            return null;
        }

        private static string? FindExeInCommonPaths(string exeName)
        {
            var programFiles = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };
            foreach (var root in programFiles)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                    continue;
                try
                {
                    var direct = Path.Combine(root, exeName);
                    if (File.Exists(direct))
                        return direct;
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        var inDir = FindExeInDirectory(new DirectoryInfo(dir), exeName);
                        if (!string.IsNullOrEmpty(inDir))
                            return inDir;
                    }
                }
                catch
                {
                    // Next path
                }
            }
            return null;
        }
    }
}
