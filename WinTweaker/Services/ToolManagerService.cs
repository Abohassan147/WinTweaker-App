using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Manages external tools: detect installed, install (winget), open, update, and log to Tools folder.
    /// Raises SessionStarted/SessionExited for overlay and auto-return.
    /// </summary>
    public sealed class ToolManagerService
    {
        private static readonly string ToolsRootFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinTweaker", "Tools");

        private static readonly string ToolsLogFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinTweaker", "Logs", "Tools");

        private ToolRunningSession? _currentSession;
        private Process? _trackedProcess;
        private bool _trackingStopped;

        public static ToolManagerService Instance { get; } = new ToolManagerService();

        /// <summary>Currently running tool session, or null.</summary>
        public ToolRunningSession? CurrentSession => _currentSession;

        /// <summary>Raised when a tool process has been started and we are tracking it.</summary>
        public event EventHandler<ToolRunningSession>? SessionStarted;

        /// <summary>Raised when the tracked process has exited (or tracking was stopped).</summary>
        public event EventHandler<ToolSessionExitedEventArgs>? SessionExited;

        /// <summary>Raised after install/update/uninstall or refresh when a tool's installed state or launch path may have changed.</summary>
        public event EventHandler<ToolStateChangedEventArgs>? ToolStateChanged;

        private ToolManagerService() { }

        /// <summary>Returns true if the line looks like winget progress bar output (Unicode block/box-drawing chars).</summary>
        public static bool ContainsProgressBarCharacters(string? line)
        {
            if (string.IsNullOrEmpty(line)) return false;
            foreach (var c in line)
            {
                if (c == '\u2588' || c == '\u2580' || c == '\u2584' || c == '\u2592' || c == '\u2593' || // blocks
                    c == '\u2500' || c == '\u2502' || c == '\u250C' || c == '\u2510' || c == '\u2514' || c == '\u2518' || // box drawing
                    c == '\u2550' || c == '\u2551' || c == '\u256A' || c == '\u25A0' || c == '\u25AC')   // more blocks
                    return true;
            }
            return false;
        }

        /// <summary>Returns the folder path for Tools logs. Ensures directory exists.</summary>
        public static string GetToolsLogFolder()
        {
            try
            {
                if (!Directory.Exists(ToolsLogFolder))
                    Directory.CreateDirectory(ToolsLogFolder);
            }
            catch { }
            return ToolsLogFolder;
        }

        /// <summary>Returns the install root for tools: %LocalAppData%\WinTweaker\Tools. Ensures directory exists.</summary>
        public static string GetToolsRootFolder()
        {
            try
            {
                if (!Directory.Exists(ToolsRootFolder))
                    Directory.CreateDirectory(ToolsRootFolder);
            }
            catch { }
            return ToolsRootFolder;
        }

        /// <summary>Returns the install path for a tool when using --location: %LocalAppData%\WinTweaker\Tools\&lt;InstallFolderName&gt;.</summary>
        public static string GetToolInstallLocation(ToolDefinition tool)
        {
            var name = string.IsNullOrEmpty(tool.InstallFolderName) ? tool.ToolKey : tool.InstallFolderName;
            return Path.Combine(GetToolsRootFolder(), name);
        }

        /// <summary>Predefined tools: System Informer, BCUninstaller, BleachBit, WinUtil, Sysinternals Autoruns. Install to %LocalAppData%\WinTweaker\Tools\&lt;Tool&gt;.</summary>
        public static IReadOnlyList<ToolDefinition> GetTools()
        {
            var toolsRoot = Environment.ExpandEnvironmentVariables(Path.Combine("%LocalAppData%", "WinTweaker", "Tools"));
            return new List<ToolDefinition>
            {
                new ToolDefinition
                {
                    ToolKey = "SystemInformer",
                    DisplayNameKey = "Tool_SystemInformer_Name",
                    DescriptionKey = "Tool_SystemInformer_Desc",
                    TipsKey = "Tool_SystemInformer_Tips",
                    WingetId = "WinsiderSS.SystemInformer",
                    ExeName = "systeminformer.exe",
                    InstallFolderName = "SystemInformer",
                    RiskLevelKey = "Tool_Risk_Advanced",
                    DetectPaths = new[]
                    {
                        Path.Combine(toolsRoot, "SystemInformer", "systeminformer.exe"),
                        @"%ProgramFiles%\System Informer\systeminformer.exe",
                        @"%ProgramFiles(x86)%\System Informer\systeminformer.exe",
                        @"%LocalAppData%\Programs\System Informer\systeminformer.exe"
                    },
                    WebsiteUrl = "https://system-informer.com/",
                    RequiresAdmin = false
                },
                new ToolDefinition
                {
                    ToolKey = "BCUninstaller",
                    DisplayNameKey = "Tool_BCUninstaller_Name",
                    DescriptionKey = "Tool_BCUninstaller_Desc",
                    TipsKey = "Tool_BCUninstaller_Tips",
                    WingetId = "Klocman.BulkCrapUninstaller",
                    ExeName = "BCUninstaller.exe",
                    InstallFolderName = "BCUninstaller",
                    RiskLevelKey = "Tool_Risk_Safe",
                    DetectPaths = new[]
                    {
                        Path.Combine(toolsRoot, "BCUninstaller", "BCUninstaller.exe"),
                        @"%ProgramFiles%\BCUninstaller\BCUninstaller.exe",
                        @"%ProgramFiles(x86)%\BCUninstaller\BCUninstaller.exe",
                        @"%LocalAppData%\Programs\BCUninstaller\BCUninstaller.exe"
                    },
                    WebsiteUrl = "https://github.com/Klocman/Bulk-Crap-Uninstaller",
                    RequiresAdmin = false
                },
                new ToolDefinition
                {
                    ToolKey = "BleachBit",
                    DisplayNameKey = "Tool_BleachBit_Name",
                    DescriptionKey = "Tool_BleachBit_Desc",
                    TipsKey = "Tool_BleachBit_Tips",
                    WingetId = "BleachBit.BleachBit",
                    ExeName = "bleachbit.exe",
                    InstallFolderName = "BleachBit",
                    RiskLevelKey = "Tool_Risk_Safe",
                    DetectPaths = new[]
                    {
                        Path.Combine(toolsRoot, "BleachBit", "bleachbit.exe"),
                        @"%ProgramFiles%\BleachBit\bleachbit.exe",
                        @"%ProgramFiles(x86)%\BleachBit\bleachbit.exe",
                        @"%LocalAppData%\Programs\BleachBit\bleachbit.exe"
                    },
                    WebsiteUrl = "https://www.bleachbit.org/",
                    RequiresAdmin = false
                },
                new ToolDefinition
                {
                    ToolKey = "WinUtil",
                    DisplayNameKey = "Tool_WinUtil_Name",
                    DescriptionKey = "Tool_WinUtil_Desc",
                    TipsKey = "Tool_WinUtil_Tips",
                    WingetId = "",
                    ExeName = "WinUtil.exe",
                    InstallFolderName = "WinUtil",
                    RiskLevelKey = "Tool_Risk_Advanced",
                    DetectPaths = new[]
                    {
                        Path.Combine(toolsRoot, "WinUtil", "WinUtil.exe"),
                        Path.Combine(toolsRoot, "WinUtil", "winutil.exe")
                    },
                    WebsiteUrl = "https://github.com/ChrisTitusTech/winutil",
                    RequiresAdmin = true,
                    // Opening WinUtil downloads and runs a script from the internet: the UI must ask first.
                    RequiresRemoteScriptConsent = true
                },
                new ToolDefinition
                {
                    ToolKey = "Autoruns",
                    DisplayNameKey = "Tool_Autoruns_Name",
                    DescriptionKey = "Tool_Autoruns_Desc",
                    TipsKey = "Tool_Autoruns_Tips",
                    WingetId = "Microsoft.Sysinternals.Autoruns",
                    ExeName = "Autoruns64.exe",
                    InstallFolderName = "Autoruns",
                    RiskLevelKey = "Tool_Risk_Advanced",
                    DetectPaths = new[]
                    {
                        Path.Combine(toolsRoot, "Autoruns", "Autoruns64.exe"),
                        Path.Combine(toolsRoot, "Autoruns", "Autoruns.exe"),
                        @"%LocalAppData%\Microsoft\WinGet\Links\Autoruns64.exe",
                        @"%LocalAppData%\Microsoft\WinGet\Links\autoruns.exe",
                        @"%ProgramFiles%\Autoruns\Autoruns64.exe",
                        @"%ProgramFiles(x86)%\Autoruns\Autoruns64.exe"
                    },
                    WebsiteUrl = "https://docs.microsoft.com/en-us/sysinternals/downloads/autoruns",
                    RequiresAdmin = false
                }
            };
        }

        /// <summary>Check if the tool is installed (sync: by path only). Prefer DetectInstalledAsync for winget/registry.</summary>
        public bool DetectInstalled(ToolDefinition tool)
        {
            return GetInstalledPath(tool) != null;
        }

        /// <summary>
        /// True when opening this tool downloads and executes a script from the internet (WinUtil: "irm … | iex").
        /// The UI must ask the user for explicit consent and then call <see cref="Open"/> with
        /// userConsentedToRemoteScript = true; without it the launch is refused.
        /// </summary>
        public static bool RequiresRemoteScriptConsent(ToolDefinition tool)
        {
            if (tool == null)
                return false;
            return tool.RequiresRemoteScriptConsent ||
                   string.Equals(tool.ToolKey, WinUtilToolKey, StringComparison.OrdinalIgnoreCase);
        }

        private const string WinUtilToolKey = "WinUtil";
        private const string AutorunsToolKey = "Autoruns";

        /// <summary>The upstream one-liner. Passed inline to PowerShell; never read back from a (user-writable) file.</summary>
        private const string WinUtilRemoteCommand = "irm https://christitus.com/win | iex";

        private static string UtcStamp(string format) => DateTime.UtcNow.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>Executable file names that count as "this tool": ExeName first, then the file names of DetectPaths.</summary>
        private static List<string> GetAcceptableExeNames(ToolDefinition tool)
        {
            var names = new List<string>();

            void Add(string? name)
            {
                if (string.IsNullOrWhiteSpace(name))
                    return;
                name = name.Trim();
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return;
                foreach (var existing in names)
                {
                    if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                names.Add(name);
            }

            Add(tool.ExeName);
            foreach (var template in tool.DetectPaths ?? Array.Empty<string>())
            {
                try
                {
                    Add(Path.GetFileName(template));
                }
                catch { }
            }

            return names;
        }

        private static bool IsAcceptableExeName(List<string> names, string? fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return false;
            foreach (var name in names)
            {
                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Looks for one of <paramref name="names"/> in <paramref name="dir"/> and at most <paramref name="maxDepth"/>
        /// levels below it. Only used on small, tool-specific folders (never on Program Files as a whole).
        /// </summary>
        private static string? FindExeBounded(string dir, List<string> names, int maxDepth)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    return null;

                foreach (var name in names)
                {
                    var candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate))
                        return candidate;
                }

                if (maxDepth <= 0)
                    return null;

                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    var found = FindExeBounded(sub, names, maxDepth - 1);
                    if (found != null)
                        return found;
                }
            }
            catch { }
            return null;
        }

        /// <summary>Known candidate locations only: DetectPaths, the tool's own folder, and winget's portable package folders.</summary>
        private static string? FindInKnownLocations(ToolDefinition tool)
        {
            var names = GetAcceptableExeNames(tool);

            // 1) Explicit candidate paths.
            foreach (var pathTemplate in tool.DetectPaths ?? Array.Empty<string>())
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(pathTemplate))
                        continue;
                    var path = Environment.ExpandEnvironmentVariables(pathTemplate);
                    if (File.Exists(path))
                        return path;
                }
                catch { }
            }

            if (names.Count == 0)
                return null;

            // 2) The tool's own folder under %LocalAppData%\WinTweaker\Tools (installers may add one sub-folder level).
            try
            {
                var name = string.IsNullOrEmpty(tool.InstallFolderName) ? tool.ToolKey : tool.InstallFolderName;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    var found = FindExeBounded(Path.Combine(ToolsRootFolder, name), names, 2);
                    if (found != null)
                        return found;
                }
            }
            catch { }

            // 3) winget portable packages: ...\WinGet\Packages\<Id>_<source>\ and the ...\WinGet\Links shims.
            if (!string.IsNullOrWhiteSpace(tool.WingetId))
            {
                var wingetRoots = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinGet")
                };

                foreach (var root in wingetRoots)
                {
                    try
                    {
                        var packages = Path.Combine(root, "Packages");
                        if (Directory.Exists(packages))
                        {
                            foreach (var dir in Directory.EnumerateDirectories(packages, tool.WingetId + "_*"))
                            {
                                var found = FindExeBounded(dir, names, 2);
                                if (found != null)
                                    return found;
                            }
                        }
                    }
                    catch { }
                }

                foreach (var root in wingetRoots)
                {
                    try
                    {
                        var found = FindExeBounded(Path.Combine(root, "Links"), names, 0);
                        if (found != null)
                            return found;
                    }
                    catch { }
                }
            }

            return null;
        }

        /// <summary>
        /// Get the path to the tool's exe if installed: custom path from settings, then known candidate paths, then
        /// the App Paths / Uninstall registry keys. Never scans Program Files or WindowsApps recursively, so it is
        /// cheap enough to call from the UI thread.
        /// </summary>
        public string? GetInstalledPath(ToolDefinition tool)
        {
            if (tool == null)
                return null;

            try
            {
                var settings = AppSettingsService.Load();
                if (settings.CustomToolPaths != null &&
                    settings.CustomToolPaths.TryGetValue(tool.ToolKey, out var custom) &&
                    !string.IsNullOrEmpty(custom) && File.Exists(custom))
                    return custom;
            }
            catch { }

            var known = FindInKnownLocations(tool);
            if (known != null)
                return known;

            return ResolveLaunchTarget(tool);
        }

        /// <summary>
        /// Resolve the exe path from the registry: App Paths, then Uninstall entries (DisplayIcon / InstallLocation).
        /// A registry entry is only trusted when the file it points to is named like the tool's executable.
        /// </summary>
        public static string? ResolveLaunchTarget(ToolDefinition tool)
        {
            if (tool == null)
                return null;

            var names = GetAcceptableExeNames(tool);
            if (names.Count == 0)
                return null;

            var hives = new List<(RegistryHive Hive, RegistryView View)>
            {
                (RegistryHive.CurrentUser, RegistryView.Default)
            };
            if (Environment.Is64BitOperatingSystem)
            {
                hives.Add((RegistryHive.LocalMachine, RegistryView.Registry64));
                hives.Add((RegistryHive.LocalMachine, RegistryView.Registry32));
            }
            else
            {
                hives.Add((RegistryHive.LocalMachine, RegistryView.Default));
            }

            // 1) App Paths\<exe>
            foreach (var (hive, view) in hives)
            {
                foreach (var exeName in names)
                {
                    try
                    {
                        using var root = RegistryKey.OpenBaseKey(hive, view);
                        using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exeName);
                        var path = CleanRegistryPath(key?.GetValue(null) as string);
                        if (path != null &&
                            IsAcceptableExeName(names, SafeGetFileName(path)) &&
                            File.Exists(path))
                            return path;
                    }
                    catch { }
                }
            }

            // 2) Uninstall entries whose display name mentions the tool.
            var tokens = GetNameTokens(tool);
            if (tokens.Count == 0)
                return null;

            foreach (var (hive, view) in hives)
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall == null) continue;

                    foreach (var subKeyName in uninstall.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = uninstall.OpenSubKey(subKeyName, false);
                            if (sub == null) continue;

                            var displayName = sub.GetValue("DisplayName") as string ?? "";
                            if (string.IsNullOrEmpty(displayName)) continue;

                            // "System Informer" must match the token "SystemInformer": compare without spaces.
                            var compactName = displayName.Replace(" ", string.Empty);
                            var matches = false;
                            foreach (var token in tokens)
                            {
                                if (compactName.Contains(token, StringComparison.OrdinalIgnoreCase))
                                {
                                    matches = true;
                                    break;
                                }
                            }
                            if (!matches) continue;

                            // DisplayIcon: only when it IS the tool's executable (not an uninstaller or an .ico).
                            var icon = CleanRegistryPath(sub.GetValue("DisplayIcon") as string);
                            if (icon != null &&
                                IsAcceptableExeName(names, SafeGetFileName(icon)) &&
                                File.Exists(icon))
                                return icon;

                            // InstallLocation\<ExeName>
                            var installLocation = CleanRegistryPath(sub.GetValue("InstallLocation") as string);
                            if (installLocation != null)
                            {
                                var found = FindExeBounded(installLocation, names, 1);
                                if (found != null)
                                    return found;
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return null;
        }

        /// <summary>Non-empty name fragments (3+ characters) used to recognise the tool's Uninstall entry.</summary>
        private static List<string> GetNameTokens(ToolDefinition tool)
        {
            var tokens = new List<string>();

            void Add(string? token)
            {
                if (string.IsNullOrWhiteSpace(token))
                    return;
                token = token.Replace(" ", string.Empty).Trim();
                // Empty/very short tokens would match (almost) every display name.
                if (token.Length < 3)
                    return;
                foreach (var existing in tokens)
                {
                    if (string.Equals(existing, token, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                tokens.Add(token);
            }

            var wingetId = tool.WingetId ?? string.Empty;
            var lastDot = wingetId.LastIndexOf('.');
            if (lastDot >= 0 && lastDot < wingetId.Length - 1)
                Add(wingetId.Substring(lastDot + 1));

            var exeName = tool.ExeName ?? string.Empty;
            if (exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                Add(exeName.Substring(0, exeName.Length - 4));

            Add(tool.ToolKey);
            return tokens;
        }

        /// <summary>Strips quotes, an icon index (",0") and expands environment variables. Null when empty.</summary>
        private static string? CleanRegistryPath(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            var path = value.Trim();
            if (path.StartsWith('"'))
            {
                var end = path.IndexOf('"', 1);
                path = end > 1 ? path.Substring(1, end - 1) : path.Trim('"');
            }
            else
            {
                var comma = path.LastIndexOf(',');
                if (comma > 0 && int.TryParse(path.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    path = path.Substring(0, comma);
            }

            path = path.Trim();
            if (path.Length == 0)
                return null;

            try
            {
                return Environment.ExpandEnvironmentVariables(path);
            }
            catch
            {
                return path;
            }
        }

        private static string? SafeGetFileName(string? path)
        {
            try
            {
                return string.IsNullOrEmpty(path) ? null : Path.GetFileName(path);
            }
            catch
            {
                return null;
            }
        }

        private static List<string> BuildWingetListArguments(ToolDefinition tool)
        {
            return new List<string>
            {
                "list", "--id", tool.WingetId, "-e", "--source", "winget",
                "--accept-source-agreements", "--disable-interactivity"
            };
        }

        /// <summary>
        /// Returns true if "winget list --id &lt;id&gt; -e --source winget" reports the package as installed.
        /// Decided by the exit code (0 = found), not by (localised) output text.
        /// </summary>
        public static async Task<bool> IsInstalledByWingetAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            if (tool == null || string.IsNullOrWhiteSpace(tool.WingetId))
                return false;

            var (exitCode, output) = await WingetRunner.RunAsync(BuildWingetListArguments(tool), null, cancellationToken).ConfigureAwait(false);
            _ = output;
            return exitCode == WingetRunner.ExitOk;
        }

        /// <summary>Returns installed version string from winget list --id &lt;id&gt; -e if parseable; otherwise null.</summary>
        public static async Task<string?> GetInstalledVersionAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            if (tool == null || string.IsNullOrWhiteSpace(tool.WingetId))
                return null;

            var (exitCode, output) = await WingetRunner.RunAsync(BuildWingetListArguments(tool), null, cancellationToken).ConfigureAwait(false);
            if (exitCode != WingetRunner.ExitOk || string.IsNullOrEmpty(output)) return null;
            return ParseVersionFromWingetList(output, tool.WingetId);
        }

        /// <summary>
        /// Extracts the version column from a "winget list" table row (Name  Id  Version  [Available]  Source).
        /// The version is the column right after the package id and is returned in full ("5.8.2", "3.2.25275.112").
        /// </summary>
        internal static string? ParseVersionFromWingetList(string output, string wingetId)
        {
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var idIndex = line.IndexOf(wingetId, StringComparison.OrdinalIgnoreCase);
                if (idIndex < 0)
                    continue;

                var afterId = line.Substring(idIndex + wingetId.Length);

                // Normal case: the first whitespace-separated token after the id is the version.
                var parts = afterId.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0)
                {
                    var token = parts[0].Trim();
                    if (token.Length > 0 && (char.IsDigit(token[0]) || ((token[0] == 'v' || token[0] == 'V') && token.Length > 1 && char.IsDigit(token[1]))))
                        return token;
                }

                // Fallback: any full dotted version after the id.
                var match = System.Text.RegularExpressions.Regex.Match(afterId, @"\d+(?:\.\d+)+(?:[-+][0-9A-Za-z.\-]+)?");
                if (match.Success)
                    return match.Value;
            }
            return null;
        }

        /// <summary>Returns true if the app appears in the registry (App Paths / Uninstall) with the tool's own executable.</summary>
        public static bool IsInstalledByRegistry(ToolDefinition tool)
        {
            return ResolveLaunchTarget(tool) != null;
        }

        /// <summary>Async detection: portable/WinUtil special-cases, then winget list (winget source only), then registry/path. Returns (isInstalled, launchPath).</summary>
        public async Task<(bool IsInstalled, string? LaunchPath)> DetectInstalledAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            // WinUtil: treat as portable script under the Tools root; no winget detection.
            if (tool.ToolKey == WinUtilToolKey)
            {
                var folder = GetToolInstallLocation(tool);
                var scriptPath = Path.Combine(folder, "WinUtil.ps1");
                var installed = File.Exists(scriptPath);
                return (installed, installed ? scriptPath : null);
            }

            // Path/registry lookups touch the disk: keep them off the caller's (UI) thread.
            var path = await Task.Run(() => GetInstalledPath(tool), cancellationToken).ConfigureAwait(false);
            if (path != null)
                return (true, path);

            var byWinget = await IsInstalledByWingetAsync(tool, cancellationToken).ConfigureAwait(false);
            return (byWinget, null);
        }

        /// <summary>Refresh tool state and raise ToolStateChanged so UI can update.</summary>
        public async Task RefreshToolStateAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            var (isInstalled, launchPath) = await DetectInstalledAsync(tool, cancellationToken).ConfigureAwait(false);
            ToolStateChanged?.Invoke(this, new ToolStateChangedEventArgs(tool, isInstalled, launchPath));
        }

        /// <summary>
        /// Run install for the tool and log output.
        /// Standard tools (including Sysinternals Autoruns) are installed with winget (--source winget, --location
        /// %LocalAppData%\WinTweaker\Tools\&lt;ToolName&gt;). The result is judged by winget's exit code: 0 = installed,
        /// 0x8A150061 = already installed, 0x8A15002B = no applicable upgrade.
        /// WinUtil only stores a marker; Autoruns falls back to a signature-verified download when winget fails.
        /// </summary>
        public async Task<InstallResult> InstallAsync(ToolDefinition tool, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            if (tool.ToolKey == WinUtilToolKey)
                return await InstallWinUtilAsync(tool, progress, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(tool.WingetId))
            {
                LogToTools("install", tool.ToolKey, "no winget id", false, -1);
                return new InstallResult { Success = false, Installed = false, ExitCode = -1 };
            }

            var result = await RunWingetPackageCommandAsync(tool, "install", progress, cancellationToken).ConfigureAwait(false);

            if (!result.Success && tool.ToolKey == AutorunsToolKey && !cancellationToken.IsCancellationRequested)
            {
                var fallback = await InstallAutorunsPortableAsync(tool, progress, cancellationToken).ConfigureAwait(false);
                fallback.Output = result.Output + Environment.NewLine + fallback.Output;
                return fallback;
            }

            return result;
        }

        /// <summary>Runs "winget install|upgrade" for the tool and maps the exit code to an <see cref="InstallResult"/>.</summary>
        private static async Task<InstallResult> RunWingetPackageCommandAsync(ToolDefinition tool, string verb, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            var logFile = Path.Combine(GetToolsLogFolder(), $"{verb}_{tool.ToolKey}_{UtcStamp("yyyyMMdd_HHmmss")}.log");
            var location = GetToolInstallLocation(tool);
            try { Directory.CreateDirectory(location); } catch { }

            // Each item is passed verbatim as one argument (no shell, no quoting problems with paths).
            var wingetArgs = new List<string>
            {
                verb, "--id", tool.WingetId, "-e", "--source", "winget",
                "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity",
                "--location", location
            };
            var commandText = "winget " + string.Join(" ", wingetArgs);
            var header = $"[{UtcStamp("yyyy-MM-dd HH:mm:ss")}Z] {commandText}" + Environment.NewLine;

            try
            {
                var (exitCode, output) = await WingetRunner.RunAsync(wingetArgs, progress, cancellationToken).ConfigureAwait(false);
                var fullOutput = header + output;
                try { File.WriteAllText(logFile, fullOutput, Encoding.UTF8); } catch { }

                // Exit codes, not (English) output text.
                var ok = exitCode == WingetRunner.ExitOk;
                var nothingToDo = exitCode == WingetRunner.ExitNoApplicableUpgrade ||
                                  (verb == "install" && exitCode == WingetRunner.ExitPackageAlreadyInstalled);
                var success = ok || nothingToDo;

                LogToTools(verb, tool.ToolKey, commandText, success, exitCode, output);

                return new InstallResult
                {
                    Success = success,
                    Output = fullOutput,
                    ExitCode = exitCode,
                    Installed = success,
                    UpToDate = verb == "install" ? nothingToDo : success
                };
            }
            catch (Exception ex)
            {
                var err = header + "Exception: " + ex.ToString();
                try { File.WriteAllText(logFile, err, Encoding.UTF8); } catch { }
                LogToTools(verb, tool.ToolKey, commandText, false, -1, ex.Message);
                return new InstallResult { Success = false, Installed = false, ExitCode = -1, Output = err, Error = ex.Message };
            }
        }

        private async Task<InstallResult> InstallWinUtilAsync(ToolDefinition tool, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            var folder = GetToolInstallLocation(tool);
            try { Directory.CreateDirectory(folder); } catch { }
            var scriptPath = Path.Combine(folder, "WinUtil.ps1");

            // The file is only a marker that the user added WinUtil; it is never executed. Opening WinUtil runs the
            // upstream one-liner directly, and only after explicit user consent (see Open).
            const string scriptContent = WinUtilRemoteCommand;
            try
            {
                await File.WriteAllTextAsync(scriptPath, scriptContent, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                LogToTools("install", tool.ToolKey, scriptPath, true, 0, "portable script");
                progress?.Report("WinUtil script saved. It will download the latest WinUtil when opened.");
                return new InstallResult
                {
                    Success = true,
                    Installed = true,
                    UpToDate = true,
                    ExitCode = 0,
                    Output = "WinUtil script saved to " + scriptPath
                };
            }
            catch (Exception ex)
            {
                LogToTools("install", tool.ToolKey, scriptPath, false, -1, ex.Message);
                return new InstallResult
                {
                    Success = false,
                    Installed = false,
                    ExitCode = -1,
                    Error = ex.Message,
                    Output = ex.ToString()
                };
            }
        }

        /// <summary>
        /// Fallback when winget is unavailable: download Autoruns.zip from Sysinternals, extract to a staging folder,
        /// and only keep the files when every executable carries a valid Microsoft Authenticode signature.
        /// </summary>
        private async Task<InstallResult> InstallAutorunsPortableAsync(ToolDefinition tool, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            var folder = GetToolInstallLocation(tool);
            try { Directory.CreateDirectory(folder); } catch { }
            var zipPath = Path.Combine(folder, "Autoruns.zip");
            var staging = Path.Combine(folder, "_staging");
            var logFile = Path.Combine(GetToolsLogFolder(), $"install_{tool.ToolKey}_{UtcStamp("yyyyMMdd_HHmmss")}.log");

            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
                {
                    progress?.Report("Downloading Autoruns.zip from Sysinternals...");
                    var bytes = await http.GetByteArrayAsync("https://download.sysinternals.com/files/Autoruns.zip", cancellationToken).ConfigureAwait(false);
                    await File.WriteAllBytesAsync(zipPath, bytes, cancellationToken).ConfigureAwait(false);
                }

                progress?.Report("Extracting Autoruns.zip...");
                TryDeleteDirectory(staging);
                Directory.CreateDirectory(staging);
                ZipFile.ExtractToDirectory(zipPath, staging, true);

                // Verify before anything from the archive can be launched.
                var executables = Directory.GetFiles(staging, "*.exe", SearchOption.AllDirectories);
                if (executables.Length == 0)
                    throw new InvalidDataException("Archive contains no executables.");
                foreach (var exe in executables)
                {
                    if (!IsSignedByMicrosoft(exe))
                        throw new System.Security.SecurityException("Authenticode verification failed: " + Path.GetFileName(exe));
                }

                foreach (var file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(staging, file);
                    var target = Path.Combine(folder, relative);
                    var targetDir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(targetDir))
                        Directory.CreateDirectory(targetDir);
                    File.Copy(file, target, true);
                }

                var exePath = Path.Combine(folder, "Autoruns64.exe");
                if (!File.Exists(exePath))
                    exePath = Path.Combine(folder, "Autoruns.exe");
                var installed = File.Exists(exePath);

                var output = $"Downloaded and extracted Autoruns to {folder}";
                try { File.WriteAllText(logFile, output, Encoding.UTF8); } catch { }
                LogToTools("install", tool.ToolKey, exePath, installed, 0, output);

                return new InstallResult
                {
                    Success = installed,
                    Installed = installed,
                    UpToDate = installed,
                    ExitCode = installed ? 0 : -1,
                    Output = output
                };
            }
            catch (Exception ex)
            {
                var err = "Autoruns portable install failed: " + ex;
                try { File.WriteAllText(logFile, err, Encoding.UTF8); } catch { }
                LogToTools("install", tool.ToolKey, folder, false, -1, ex.Message);
                return new InstallResult
                {
                    Success = false,
                    Installed = false,
                    ExitCode = -1,
                    Error = ex.Message,
                    Output = err
                };
            }
            finally
            {
                TryDeleteDirectory(staging);
                try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, true);
            }
            catch { }
        }

        #region Authenticode verification

        private static readonly Guid WintrustActionGenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

        /// <summary>True when Windows accepts the file's embedded Authenticode signature (chain to a trusted root, file not modified).</summary>
        private static bool HasValidAuthenticodeSignature(string filePath)
        {
            var pathPtr = IntPtr.Zero;
            var fileInfoPtr = IntPtr.Zero;
            try
            {
                pathPtr = Marshal.StringToHGlobalUni(filePath);

                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = pathPtr,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };
                fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = fileInfoPtr,
                    dwStateAction = 0,       // WTD_STATEACTION_IGNORE
                    dwProvFlags = 0x00000010 // WTD_REVOCATION_CHECK_NONE (no network access)
                };

                var action = WintrustActionGenericVerifyV2;
                return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(fileInfoPtr);
                if (pathPtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(pathPtr);
            }
        }

        /// <summary>Valid Authenticode signature AND the signing certificate belongs to Microsoft Corporation.</summary>
        private static bool IsSignedByMicrosoft(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                    return false;

                if (!HasValidAuthenticodeSignature(filePath))
                    return false;

#pragma warning disable SYSLIB0057 // CreateFromSignedFile is the only managed way to read the embedded signer certificate.
                using var certificate = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
                var subject = certificate.Subject ?? string.Empty;
                return subject.Contains("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        #endregion

        /// <summary>
        /// Open the tool and start tracking. Returns session or null if launch failed or was refused.
        /// Tools for which <see cref="RequiresRemoteScriptConsent"/> is true (WinUtil) download and run a remote script:
        /// they are only started when <paramref name="userConsentedToRemoteScript"/> is true, i.e. after the UI asked
        /// the user explicitly.
        /// </summary>
        public ToolRunningSession? Open(ToolDefinition tool, bool userConsentedToRemoteScript = false)
        {
            if (tool == null)
                return null;

            if (RequiresRemoteScriptConsent(tool))
            {
                if (!userConsentedToRemoteScript)
                {
                    LogToTools("open", tool.ToolKey, "refused: remote script requires explicit user consent", false, -1);
                    return null;
                }

                return OpenWinUtil(tool);
            }

            var exePath = GetInstalledPath(tool);
            if (string.IsNullOrEmpty(exePath))
                return null;

            // Autoruns may come from a plain download: never start it unless Microsoft's signature is intact.
            if (tool.ToolKey == AutorunsToolKey && !IsSignedByMicrosoft(exePath))
            {
                LogToTools("open", tool.ToolKey, exePath + " refused: invalid or non-Microsoft signature", false, -1);
                return null;
            }

            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? ""
                };
                var process = Process.Start(startInfo);
                if (process == null)
                    return null;

                return BeginTracking(tool, process, exePath);
            }
            catch (Exception ex)
            {
                LogToTools("open", tool.ToolKey, exePath ?? "", false, -1, ex.Message);
                return null;
            }
        }

        /// <summary>Only reached after explicit user consent (see <see cref="Open"/>).</summary>
        private ToolRunningSession? OpenWinUtil(ToolDefinition tool)
        {
            var folder = GetToolInstallLocation(tool);
            var scriptPath = Path.Combine(folder, "WinUtil.ps1");
            if (!File.Exists(scriptPath))
                return null;

            try
            {
                // Run the fixed upstream command; the local .ps1 is only a marker and is not executed (it lives in a
                // user-writable folder and could have been altered).
                var startInfo = new ProcessStartInfo
                {
                    FileName = ProcessRunner.GetWindowsPowerShellPath(),
                    UseShellExecute = true,
                    WorkingDirectory = folder
                };
                startInfo.ArgumentList.Add("-NoProfile");
                startInfo.ArgumentList.Add("-Command");
                startInfo.ArgumentList.Add(WinUtilRemoteCommand);

                var process = Process.Start(startInfo);
                if (process == null)
                    return null;

                return BeginTracking(tool, process, scriptPath);
            }
            catch (Exception ex)
            {
                LogToTools("open", tool.ToolKey, scriptPath, false, -1, ex.Message);
                return null;
            }
        }

        private ToolRunningSession BeginTracking(ToolDefinition tool, Process process, string launchPath)
        {
            var startTime = DateTime.UtcNow;
            var session = new ToolRunningSession(tool, process.Id, startTime, launchPath);
            _currentSession = session;
            _trackedProcess = process;
            _trackingStopped = false;

            LogToTools("open", tool.ToolKey, launchPath + " pid=" + process.Id, true, 0, null, startTime);

            try
            {
                process.EnableRaisingEvents = true;
                process.Exited += OnTrackedProcessExited;
            }
            catch
            {
                // Process already gone or not accessible: the session simply is not tracked to exit.
            }

            SessionStarted?.Invoke(this, session);
            return session;
        }

        private void OnTrackedProcessExited(object? sender, EventArgs e)
        {
            if (sender is not Process process)
                return;
            process.Exited -= OnTrackedProcessExited;

            var session = _currentSession;
            var stopped = _trackingStopped;
            _currentSession = null;
            _trackedProcess = null;

            if (session == null)
                return;

            var exitCode = 0;
            try { exitCode = process.ExitCode; } catch { }
            var duration = session.StartTime != default ? (DateTime.UtcNow - session.StartTime).TotalSeconds : 0;
            LogToTools("exit", session.Tool.ToolKey, session.ExePath ?? "", true, exitCode, startTime: session.StartTime, durationSeconds: duration);

            SessionExited?.Invoke(this, new ToolSessionExitedEventArgs(session, exitCode, duration, stopped));
        }

        /// <summary>Stop tracking the current session (dismiss overlay, do not wait for process).</summary>
        public void StopTracking()
        {
            _trackingStopped = true;
            if (_trackedProcess != null)
            {
                try
                {
                    _trackedProcess.Exited -= OnTrackedProcessExited;
                }
                catch { }
                _trackedProcess = null;
            }
            var session = _currentSession;
            _currentSession = null;
            if (session != null)
                SessionExited?.Invoke(this, new ToolSessionExitedEventArgs(session, -1, 0, stoppedByUser: true));
        }

        /// <summary>
        /// Run winget upgrade for the tool (--source winget, --location so the upgrade stays in WinTweaker\Tools).
        /// Judged by exit code: 0 = upgraded, 0x8A15002B = no applicable upgrade (already up to date). Any other exit
        /// code is a failure and is reported as such (Success = false, Installed = false).
        /// WinUtil has nothing to update locally; Autoruns falls back to a verified re-download when winget fails.
        /// </summary>
        public async Task<InstallResult> UpdateAsync(ToolDefinition tool, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            if (tool.ToolKey == WinUtilToolKey)
                return await InstallWinUtilAsync(tool, progress, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(tool.WingetId))
            {
                LogToTools("upgrade", tool.ToolKey, "no winget id", false, -1);
                return new InstallResult { Success = false, Installed = false, ExitCode = -1 };
            }

            var result = await RunWingetPackageCommandAsync(tool, "upgrade", progress, cancellationToken).ConfigureAwait(false);

            if (!result.Success && tool.ToolKey == AutorunsToolKey && !cancellationToken.IsCancellationRequested)
            {
                var fallback = await InstallAutorunsPortableAsync(tool, progress, cancellationToken).ConfigureAwait(false);
                fallback.Output = result.Output + Environment.NewLine + fallback.Output;
                return fallback;
            }

            return result;
        }

        private static readonly object ToolsLogGate = new object();

        private static void LogToTools(string action, string toolKey, string detail, bool success, int exitCode = 0, string? output = null, DateTime? startTime = null, double durationSeconds = 0)
        {
            try
            {
                var dir = GetToolsLogFolder();
                var file = Path.Combine(dir, "tools.log");
                var invariant = CultureInfo.InvariantCulture;
                var line = $"{UtcStamp("yyyy-MM-dd HH:mm:ss")}Z | {action} | {toolKey} | {detail} | {(success ? "OK" : "FAIL")} | exitCode={exitCode.ToString(invariant)}";
                if (startTime.HasValue)
                    line += $" | start={startTime.Value.ToString("yyyy-MM-dd HH:mm:ss", invariant)}Z";
                if (durationSeconds > 0)
                    line += $" | durationSec={durationSeconds.ToString("F1", invariant)}";
                if (!string.IsNullOrEmpty(output))
                    line += " | " + output.Replace("\r", " ").Replace("\n", " ").Trim();
                line += Environment.NewLine;
                lock (ToolsLogGate)
                {
                    File.AppendAllText(file, line);
                }
            }
            catch { }
        }
    }

    public sealed class InstallResult
    {
        public bool Success { get; set; }
        public string Output { get; set; } = string.Empty;
        public int ExitCode { get; set; }
        public string? Error { get; set; }
        /// <summary>True when package is installed (including "already installed" / "no upgrade found").</summary>
        public bool Installed { get; set; }
        /// <summary>True when no upgrade was needed (e.g. "no applicable upgrade found").</summary>
        public bool UpToDate { get; set; }
    }

    public sealed class ToolSessionExitedEventArgs : EventArgs
    {
        public ToolRunningSession Session { get; }
        public int ExitCode { get; }
        public double DurationSeconds { get; }
        public bool StoppedByUser { get; }

        public ToolSessionExitedEventArgs(ToolRunningSession session, int exitCode, double durationSeconds, bool stoppedByUser)
        {
            Session = session;
            ExitCode = exitCode;
            DurationSeconds = durationSeconds;
            StoppedByUser = stoppedByUser;
        }
    }

    public sealed class ToolStateChangedEventArgs : EventArgs
    {
        public ToolDefinition Tool { get; }
        public bool IsInstalled { get; }
        public string? LaunchPath { get; }

        public ToolStateChangedEventArgs(ToolDefinition tool, bool isInstalled, string? launchPath)
        {
            Tool = tool;
            IsInstalled = isInstalled;
            LaunchPath = launchPath;
        }
    }
}
