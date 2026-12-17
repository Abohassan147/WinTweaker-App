using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using WinTweaker.Helpers;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Scans and removes Appx/UWP packages via PowerShell. Logs actions to a local file.
    /// </summary>
    public class AppxDebloatService
    {
        private static readonly string LogFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinTweaker", "DebloatLogs");
        private static readonly string LogFile = Path.Combine(LogFolder, "debloat.log");

        /// <summary>Package family name prefixes we never remove (Edge, WebView2, Store, Security/Defender, etc.).</summary>
        private static readonly HashSet<string> NeverRemovePrefixes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft.MicrosoftEdge",
            "Microsoft.Edge",
            "Microsoft.WebView2",
            "Microsoft.Win32WebViewHost",
            // Store, licensing and winget (App Installer)
            "Microsoft.WindowsStore",
            "Microsoft.StorePurchaseApp",
            "Microsoft.DesktopAppInstaller",
            "Microsoft.Services.Store.Engagement",
            // Frameworks / runtimes other apps depend on
            "Microsoft.NET.Native",
            "Microsoft.WinAppRuntime",
            "MicrosoftCorporationII.WinAppRuntime",
            "Microsoft.DirectXRuntime",
            // Codecs / media extensions (photos, video and browsers rely on them)
            "Microsoft.HEIFImageExtension",
            "Microsoft.HEVCVideoExtension",
            "Microsoft.VP9VideoExtensions",
            "Microsoft.WebpImageExtension",
            "Microsoft.AV1VideoExtension",
            "Microsoft.RawImageExtension",
            "Microsoft.WebMediaExtensions",
            "Microsoft.MPEG2VideoExtension",
            "Microsoft.AVCEncoderVideoExtension",
            // Core shell packages
            "MicrosoftWindows.Client.CBS",
            "MicrosoftWindows.Client.Core",
            "MicrosoftWindows.Client.LKG",
            "windows.immersivecontrolpanel",
            "Microsoft.Windows.Security",
            "Microsoft.SecHealthUI",
            "Microsoft.WindowsDefender",
            "Microsoft.Windows.SecHealthUI",
            "Microsoft.Windows.ShellExperienceHost",
            "Microsoft.Windows.Cortana",
            "Microsoft.Windows.Runtime",
            "Microsoft.VCLibs",
            "Microsoft.UI.Xaml",
            "Microsoft.WindowsAppRuntime",
            "Microsoft.GamingApp",
            "Microsoft.ECApp",
            "Microsoft.AAD.BrokerPlugin",
            "Microsoft.AccountsControl",
            "Microsoft.LockApp",
            "Microsoft.Windows.AssignedAccessLockScreen",
            "Microsoft.Windows.CredDialogHost",
            "Microsoft.Windows.OOBENetworkCaptivePortal",
            "Microsoft.Windows.OOBENetworkConnectionFlow",
            "Microsoft.Windows.SecureAssessmentBrowser",
            "Microsoft.Windows.StartMenuExperienceHost",
            "Microsoft.Windows.ShellExperienceHost",
            "Windows.InputExperience",
            "Microsoft.InputApp",
            "Microsoft.Windows.ImmersiveControlPanel",
            "Microsoft.Windows.Search",
            "Microsoft.Windows.NarratorQuickStart",
            "Microsoft.Windows.ParentalControls",
            "Microsoft.Windows.PeopleExperienceHost",
            "Microsoft.Windows.XGpuEjectDialog",
            "Microsoft.Windows.AssignedAccessLockScreen",
            "Microsoft.AsyncTextService",
            "Microsoft.BioEnrollment",
            "Microsoft.AccountsControl",
            "Microsoft.CredDialogHost",
        };

        /// <summary>
        /// Safe to remove: consumer/promo apps and Xbox overlays. Matched against the exact package name or a dotted
        /// child ("name.*"), never as a bare prefix, so sibling packages are not swept in.
        /// </summary>
        private static readonly string[] SafeToRemovePatterns =
        {
            "Microsoft.BingWeather", "Microsoft.GetHelp", "Microsoft.Getstarted",
            "Microsoft.Microsoft3DViewer", "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftSolitaireCollection",
            "Microsoft.MixedReality", "Microsoft.People", "Microsoft.Print3D",
            "Microsoft.SkypeApp", "Microsoft.Wallet", "Microsoft.WindowsAlarms",
            "Microsoft.windowscommunicationsapps", "Microsoft.WindowsFeedbackHub",
            "Microsoft.WindowsMaps", "Microsoft.WindowsSoundRecorder", "Microsoft.Xbox.TCUI",
            "Microsoft.XboxGameOverlay", "Microsoft.XboxGamingOverlay",
            "Microsoft.XboxSpeechToTextOverlay", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo",
            "Microsoft.549981C3F5F10", // Cortana consumer
            "Microsoft.Todos", "Microsoft.PowerAutomateDesktop",
            "Microsoft.WindowsPhotoViewer",
            "Microsoft.Teams"
        };

        /// <summary>Optional: useful built-in apps and widgets — removable, but only as the user's explicit choice.</summary>
        private static readonly string[] OptionalPatterns =
        {
            "Microsoft.Windows.Widgets", "Microsoft.Widgets",
            "Microsoft.Windows.ContentDeliveryManager", "Microsoft.Paint",
            "Microsoft.Whiteboard", "Microsoft.StickyNotes", "Microsoft.MicrosoftStickyNotes", "Microsoft.MSPaint",
            "Microsoft.ScreenSketch", "Microsoft.Windows.Photos", "Microsoft.WindowsCamera"
        };

        public static string GetLogFilePath() => LogFile;

        private static void EnsureLogFolder()
        {
            try
            {
                if (!Directory.Exists(LogFolder))
                    Directory.CreateDirectory(LogFolder);
            }
            catch { /* best effort */ }
        }

        public void Log(string action, string packageName, bool success, string? errorMessage = null)
        {
            EnsureLogFolder();
            try
            {
                var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                var line = $"{timestamp}Z | {action} | {packageName} | {(success ? "OK" : "FAIL")} | {errorMessage ?? ""}{Environment.NewLine}";
                File.AppendAllText(LogFile, line);
            }
            catch { /* best effort */ }
        }

        /// <summary>
        /// Scans installed Appx packages for the current user via PowerShell.
        /// </summary>
        public async Task<List<AppxPackageInfo>> ScanPackagesAsync(IProgress<string?>? progress = null)
        {
            progress?.Report("Scanning Appx packages...");
            var list = await Task.Run(() =>
            {
                const string script = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Get-AppxPackage | Select-Object Name, PackageFullName, PackageFamilyName, Publisher, InstallLocation, NonRemovable, IsFramework | ConvertTo-Json -Compress -Depth 3
";
                if (!TryRunPowerShell(script, out var json) || string.IsNullOrWhiteSpace(json))
                    return new List<AppxPackageInfo>();

                var packages = new List<AppxPackageInfo>();
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                            AddFromJsonElement(packages, el);
                    }
                    else
                        AddFromJsonElement(packages, doc.RootElement);
                }
                catch
                {
                    // Single object
                    try
                    {
                        var single = JsonSerializer.Deserialize(json, WinTweakerJsonContext.Default.PsAppxRow);
                        if (single != null)
                            packages.Add(ToAppxPackageInfo(single));
                    }
                    catch { /* ignore */ }
                }

                foreach (var p in packages)
                    p.Category = Categorize(p);
                return packages;
            }).ConfigureAwait(false);

            progress?.Report(null);
            return list;
        }

        /// <summary>JSON string or null (null / missing / non-string values never throw).</summary>
        private static string? GetStringOrNull(JsonElement el, string property)
        {
            if (!el.TryGetProperty(property, out var value))
                return null;
            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        /// <summary>JSON boolean; null / missing (older Windows builds) / anything else counts as false.</summary>
        private static bool GetBoolOrFalse(JsonElement el, string property)
        {
            if (!el.TryGetProperty(property, out var value))
                return false;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.String => bool.TryParse(value.GetString(), out var parsed) && parsed,
                JsonValueKind.Number => value.TryGetInt32(out var number) && number != 0,
                _ => false
            };
        }

        private static void AddFromJsonElement(List<AppxPackageInfo> packages, JsonElement el)
        {
            try
            {
                if (el.ValueKind != JsonValueKind.Object)
                    return;

                var row = new PsAppxRow
                {
                    Name = GetStringOrNull(el, "Name"),
                    PackageFullName = GetStringOrNull(el, "PackageFullName"),
                    PackageFamilyName = GetStringOrNull(el, "PackageFamilyName"),
                    Publisher = GetStringOrNull(el, "Publisher"),
                    InstallLocation = GetStringOrNull(el, "InstallLocation"),
                    NonRemovable = GetBoolOrFalse(el, "NonRemovable"),
                    IsFramework = GetBoolOrFalse(el, "IsFramework")
                };
                if (!string.IsNullOrEmpty(row.PackageFullName))
                    packages.Add(ToAppxPackageInfo(row));
            }
            catch { /* skip malformed */ }
        }

        private static AppxPackageInfo ToAppxPackageInfo(PsAppxRow r)
        {
            return new AppxPackageInfo
            {
                Name = r.Name ?? string.Empty,
                PackageFullName = r.PackageFullName ?? string.Empty,
                PackageFamilyName = r.PackageFamilyName ?? string.Empty,
                Publisher = r.Publisher ?? string.Empty,
                InstallLocation = r.InstallLocation ?? string.Empty,
                IsSystem = r.NonRemovable,
                IsFramework = r.IsFramework,
                IsHidden = false
            };
        }

        /// <summary>Package identity name: Name, or the part of the family/full name before the first '_'.</summary>
        private static string GetIdentityName(string? name, string? familyName, string? fullName)
        {
            if (!string.IsNullOrWhiteSpace(name))
                return name.Trim();
            foreach (var candidate in new[] { familyName, fullName })
            {
                if (string.IsNullOrWhiteSpace(candidate))
                    continue;
                var idx = candidate.IndexOf('_');
                return (idx > 0 ? candidate.Substring(0, idx) : candidate).Trim();
            }
            return string.Empty;
        }

        /// <summary>Family name: stored value, or derived from the full name (Name_Version_Arch_ResourceId_PublisherId -> Name_PublisherId).</summary>
        private static string GetFamilyName(string? familyName, string? fullName)
        {
            if (!string.IsNullOrWhiteSpace(familyName))
                return familyName.Trim();
            if (string.IsNullOrWhiteSpace(fullName))
                return string.Empty;
            var parts = fullName.Trim().Split('_');
            if (parts.Length >= 5 && parts[0].Length > 0 && parts[^1].Length > 0)
                return parts[0] + "_" + parts[^1];
            return string.Empty;
        }

        /// <summary>Exact name or a dotted child of it ("Microsoft.MixedReality" matches "Microsoft.MixedReality.Portal").</summary>
        private static bool MatchesNameOrChild(string name, string pattern)
        {
            if (name.Length == 0)
                return false;
            if (string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase))
                return true;
            return name.Length > pattern.Length &&
                   name[pattern.Length] == '.' &&
                   name.StartsWith(pattern, StringComparison.OrdinalIgnoreCase);
        }

        private static string Categorize(AppxPackageInfo p)
        {
            var name = GetIdentityName(p.Name, p.PackageFamilyName, p.PackageFullName);

            // Never-remove stays a prefix match on purpose (errs on the side of keeping things).
            foreach (var prefix in NeverRemovePrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return "Do not remove";
            }

            // Anything Windows itself marks non-removable, and every framework package, is off limits.
            if (p.IsSystem || p.IsFramework)
                return "Do not remove";

            foreach (var pattern in SafeToRemovePatterns)
            {
                if (MatchesNameOrChild(name, pattern))
                    return "Safe to remove";
            }

            foreach (var pattern in OptionalPatterns)
            {
                if (MatchesNameOrChild(name, pattern))
                    return "Optional";
            }

            // Unknown first-party packages are assumed to be needed (runtimes, codecs, shell components, ...).
            if (name.Length == 0 ||
                name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("MicrosoftWindows.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase))
                return "Do not remove";

            return "Optional";
        }

        /// <summary>Single-quoted PowerShell literal body ('' escapes a quote).</summary>
        private static string PsQuote(string? value) => (value ?? string.Empty).Replace("'", "''");

        private const string PsCatchAndFail = "catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";

        /// <summary>Escapes PowerShell -like wildcard characters with a backtick.</summary>
        private static string EscapePsWildcards(string value)
        {
            var sb = new StringBuilder(value.Length + 4);
            foreach (var c in value)
            {
                if (c == '*' || c == '?' || c == '[' || c == ']' || c == '`')
                    sb.Append('`');
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// PowerShell script block selecting provisioned packages of exactly this app: DisplayName equals the package
        /// name, or PackageName starts with "name_" (so "Microsoft.Xbox" can never match "Microsoft.XboxGameOverlay").
        /// </summary>
        private static string BuildProvisionedFilter(string identityName)
        {
            return "{ $_.DisplayName -eq '" + PsQuote(identityName) + "' -or $_.PackageName -like '" +
                   PsQuote(EscapePsWildcards(identityName)) + "_*' }";
        }

        /// <summary>Script that removes the provisioned (new-user) copies of one app; optional extra statement inside the same try.</summary>
        private static string BuildProvisionedRemovalScript(string identityName, string? extraStatement)
        {
            var sb = new StringBuilder();
            sb.Append("try {\n");
            sb.Append("  Get-AppxProvisionedPackage -Online -ErrorAction Stop | Where-Object ")
              .Append(BuildProvisionedFilter(identityName))
              .Append(" | ForEach-Object {\n");
            sb.Append("    Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction Stop | Out-Null\n");
            sb.Append("  }\n");
            if (!string.IsNullOrEmpty(extraStatement))
                sb.Append("  ").Append(extraStatement).Append('\n');
            sb.Append("} ").Append(PsCatchAndFail).Append('\n');
            return sb.ToString();
        }

        private static string FirstLine(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "PowerShell failed";
            var trimmed = text.Trim();
            var idx = trimmed.IndexOfAny(new[] { '\r', '\n' });
            return idx > 0 ? trimmed.Substring(0, idx) : trimmed;
        }

        /// <summary>Returns true if the package is in the never-remove list (safe default: do not allow removal).</summary>
        public bool IsNeverRemove(AppxPackageInfo p)
        {
            return string.Equals(p.Category, "Do not remove", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Remove for current user only (Remove-AppxPackage).</summary>
        public async Task<(int Removed, int Failed)> RemoveForCurrentUserAsync(
            IReadOnlyList<AppxPackageInfo> packages,
            IProgress<string?>? progress,
            Func<string, bool>? confirmRemoval = null)
        {
            int removed = 0, failed = 0;
            foreach (var p in packages)
            {
                if (IsNeverRemove(p))
                {
                    Log("Skip (do not remove)", p.PackageFullName, true);
                    continue;
                }
                if (confirmRemoval != null && !confirmRemoval(p.PackageFullName))
                    continue;

                progress?.Report($"Removing {p.Name}...");
                if (string.IsNullOrWhiteSpace(p.PackageFullName))
                {
                    failed++;
                    Log("RemoveCurrentUser", p.Name, false, "Missing package full name");
                    continue;
                }

                var script = "try { Remove-AppxPackage -Package '" + PsQuote(p.PackageFullName) + "' -ErrorAction Stop } " + PsCatchAndFail;
                var (ok, error) = await Task.Run(() =>
                {
                    var success = TryRunPowerShell(script, out var text, RemovalTimeout);
                    return (success, text);
                }).ConfigureAwait(false);
                if (ok)
                { removed++; Log("RemoveCurrentUser", p.PackageFullName, true); }
                else
                { failed++; Log("RemoveCurrentUser", p.PackageFullName, false, FirstLine(error)); }
            }
            return (removed, failed);
        }

        /// <summary>Remove provisioned package (for new users) and then remove for current user.</summary>
        public async Task<(int Removed, int Failed)> RemoveForAllUsersAsync(
            IReadOnlyList<AppxPackageInfo> packages,
            IProgress<string?>? progress,
            Func<string, bool>? confirmRemoval = null)
        {
            int removed = 0, failed = 0;
            foreach (var p in packages)
            {
                if (IsNeverRemove(p))
                {
                    Log("Skip (do not remove)", p.PackageFullName, true);
                    continue;
                }
                if (confirmRemoval != null && !confirmRemoval(p.PackageFullName))
                    continue;

                progress?.Report($"Removing (all users) {p.Name}...");
                var identityName = GetIdentityName(p.Name, p.PackageFamilyName, p.PackageFullName);
                if (string.IsNullOrWhiteSpace(p.PackageFullName) || identityName.Length == 0)
                {
                    failed++;
                    Log("RemoveAllUsers", p.Name, false, "Missing package identity");
                    continue;
                }
                if (!AdminHelper.IsAdmin)
                {
                    failed++;
                    Log("RemoveAllUsers", p.PackageFullName, false, "Administrator rights required");
                    continue;
                }

                var script = BuildProvisionedRemovalScript(
                    identityName,
                    "Remove-AppxPackage -Package '" + PsQuote(p.PackageFullName) + "' -AllUsers -ErrorAction Stop");
                var (ok, error) = await Task.Run(() =>
                {
                    var success = TryRunPowerShell(script, out var text, RemovalTimeout);
                    return (success, text);
                }).ConfigureAwait(false);
                if (ok)
                { removed++; Log("RemoveAllUsers", p.PackageFullName, true); }
                else
                { failed++; Log("RemoveAllUsers", p.PackageFullName, false, FirstLine(error)); }
            }
            return (removed, failed);
        }

        /// <summary>Prevent reinstall for new users: remove provisioned package only.</summary>
        public async Task<(int Removed, int Failed)> PreventReinstallAsync(
            IReadOnlyList<AppxPackageInfo> packages,
            IProgress<string?>? progress,
            Func<string, bool>? confirmRemoval = null)
        {
            int removed = 0, failed = 0;
            foreach (var p in packages)
            {
                if (IsNeverRemove(p))
                {
                    Log("Skip (do not remove)", p.PackageFullName, true);
                    continue;
                }
                if (confirmRemoval != null && !confirmRemoval(p.PackageFullName))
                    continue;

                progress?.Report($"Prevent reinstall {p.Name}...");
                var identityName = GetIdentityName(p.Name, p.PackageFamilyName, p.PackageFullName);
                if (identityName.Length == 0)
                {
                    failed++;
                    Log("PreventReinstall", p.PackageFullName, false, "Missing package identity");
                    continue;
                }
                if (!AdminHelper.IsAdmin)
                {
                    failed++;
                    Log("PreventReinstall", p.PackageFullName, false, "Administrator rights required");
                    continue;
                }

                var script = BuildProvisionedRemovalScript(identityName, null);
                var (ok, error) = await Task.Run(() =>
                {
                    var success = TryRunPowerShell(script, out var text, RemovalTimeout);
                    return (success, text);
                }).ConfigureAwait(false);
                if (ok)
                { removed++; Log("PreventReinstall", p.PackageFullName, true); }
                else
                { failed++; Log("PreventReinstall", p.PackageFullName, false, FirstLine(error)); }
            }
            return (removed, failed);
        }

        /// <summary>Export package list to JSON file (PackageFullName, InstallLocation, etc.).</summary>
        public async Task<string?> ExportToJsonAsync(IReadOnlyList<AppxPackageInfo> packages, string filePath)
        {
            await Task.Run(() =>
            {
                EnsureLogFolder();
                var dto = packages.Select(p => new ExportEntry
                {
                    PackageFullName = p.PackageFullName,
                    PackageFamilyName = p.PackageFamilyName,
                    Name = p.Name,
                    Publisher = p.Publisher,
                    InstallLocation = p.InstallLocation,
                    Category = p.Category
                }).ToList();
                var dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var listTypeInfo = WinTweakerJsonContext.Default.GetTypeInfo(typeof(List<ExportEntry>))!;
                var json = JsonSerializer.Serialize(dto, listTypeInfo);
                File.WriteAllText(filePath, json);
            }).ConfigureAwait(false);
            Log("Export", filePath, true);
            return filePath;
        }

        /// <summary>
        /// Restore: packages that are still installed are skipped; for the rest, first try
        /// Add-AppxPackage -RegisterByFamilyName (works while the package is still staged on the machine), then fall back
        /// to registering AppxManifest.xml from the saved InstallLocation. Returns (restored, failed, noPath).
        /// </summary>
        public async Task<(int Restored, int Failed, int NoPath)> RestoreFromJsonAsync(
            string filePath,
            IProgress<string?>? progress)
        {
            if (!File.Exists(filePath))
                return (0, 0, 0);
            List<ExportEntry>? entries;
            try
            {
                var json = await File.ReadAllTextAsync(filePath).ConfigureAwait(false);
                var listTypeInfo = WinTweakerJsonContext.Default.GetTypeInfo(typeof(List<ExportEntry>))!;
                entries = (List<ExportEntry>?)JsonSerializer.Deserialize(json, listTypeInfo);
            }
            catch
            {
                return (0, 1, 0);
            }
            if (entries == null || entries.Count == 0)
                return (0, 0, 0);

            // One PowerShell call to learn what is already installed for this user (instead of one process per entry).
            var (installedFullNames, installedFamilies) = await Task.Run(() =>
            {
                var fullNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                const string listScript = "Get-AppxPackage | ForEach-Object { $_.PackageFullName + '|' + $_.PackageFamilyName }";
                if (TryRunPowerShell(listScript, out var listing))
                {
                    foreach (var rawLine in listing.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = rawLine.Trim().Split('|');
                        if (parts.Length > 0 && parts[0].Length > 0)
                            fullNames.Add(parts[0]);
                        if (parts.Length > 1 && parts[1].Length > 0)
                            families.Add(parts[1]);
                    }
                }
                return (fullNames, families);
            }).ConfigureAwait(false);

            int restored = 0, failed = 0, noPath = 0;
            foreach (var e in entries)
            {
                if (e == null)
                    continue;

                var label = !string.IsNullOrEmpty(e.PackageFullName) ? e.PackageFullName : (e.Name ?? "");
                var family = GetFamilyName(e.PackageFamilyName, e.PackageFullName);

                if ((!string.IsNullOrEmpty(e.PackageFullName) && installedFullNames.Contains(e.PackageFullName)) ||
                    (family.Length > 0 && installedFamilies.Contains(family)))
                {
                    Log("Restore", label, true, "Skipped: already installed");
                    continue;
                }

                progress?.Report($"Restore {e.Name}...");

                string? manifest = null;
                try
                {
                    if (!string.IsNullOrWhiteSpace(e.InstallLocation) && Directory.Exists(e.InstallLocation))
                    {
                        var candidate = Path.Combine(e.InstallLocation, "AppxManifest.xml");
                        if (File.Exists(candidate))
                            manifest = candidate;
                    }
                }
                catch
                {
                    manifest = null;
                }

                if (family.Length == 0 && manifest == null)
                {
                    noPath++;
                    Log("Restore", label, false, "No family name and no AppxManifest.xml at the saved install path");
                    continue;
                }

                var sb = new StringBuilder();
                sb.Append("$ok = $false\n$msg = ''\n");
                if (family.Length > 0)
                {
                    // Works even after the per-user folder registration is gone, as long as the package is staged.
                    sb.Append("try { Add-AppxPackage -RegisterByFamilyName -MainPackage '")
                      .Append(PsQuote(family))
                      .Append("' -ErrorAction Stop; $ok = $true } catch { $msg = $_.Exception.Message }\n");
                }
                if (manifest != null)
                {
                    sb.Append("if (-not $ok) { try { Add-AppxPackage -Register -Path '")
                      .Append(PsQuote(manifest))
                      .Append("' -DisableDevelopmentMode -ErrorAction Stop; $ok = $true } catch { $msg = $_.Exception.Message } }\n");
                }
                sb.Append("if (-not $ok) { [Console]::Error.WriteLine($msg); exit 1 }\n");

                var script = sb.ToString();
                var (ok, error) = await Task.Run(() =>
                {
                    var success = TryRunPowerShell(script, out var text, RemovalTimeout);
                    return (success, text);
                }).ConfigureAwait(false);
                if (ok)
                { restored++; Log("Restore", label, true); }
                else
                { failed++; Log("Restore", label, false, FirstLine(error)); }
            }
            return (restored, failed, noPath);
        }

        private static readonly TimeSpan DefaultPowerShellTimeout = TimeSpan.FromSeconds(120);
        private static readonly TimeSpan RemovalTimeout = TimeSpan.FromMinutes(5);

        private static bool TryRunPowerShell(string script, out string output)
            => TryRunPowerShell(script, out output, DefaultPowerShellTimeout);

        /// <summary>
        /// Runs a script in Windows PowerShell. The script is passed with -EncodedCommand (no quoting / stdin parsing
        /// issues), stdout and stderr are drained concurrently, and the process tree is killed after
        /// <paramref name="timeout"/>. Returns true only when the process finished by itself with exit code 0; on failure
        /// <paramref name="output"/> holds the error text.
        /// </summary>
        private static bool TryRunPowerShell(string script, out string output, TimeSpan timeout)
        {
            output = string.Empty;
            try
            {
                const string prelude =
                    "$ProgressPreference = 'SilentlyContinue'\n" +
                    "try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }\n";
                var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(prelude + script));

                var psi = new ProcessStartInfo
                {
                    FileName = ProcessRunner.GetWindowsPowerShellPath(),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-ExecutionPolicy");
                psi.ArgumentList.Add("Bypass");
                psi.ArgumentList.Add("-OutputFormat");
                psi.ArgumentList.Add("Text");
                psi.ArgumentList.Add("-EncodedCommand");
                psi.ArgumentList.Add(encoded);

                var result = ProcessRunner.Run(psi, timeout);

                if (!result.Started)
                {
                    output = result.StdErr;
                    return false;
                }
                if (result.TimedOut || result.Canceled)
                {
                    output = "PowerShell timed out";
                    return false;
                }
                if (result.ExitCode != 0)
                {
                    output = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
                    return false;
                }

                output = result.StdOut;
                return true;
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        internal class PsAppxRow
        {
            [JsonPropertyName("Name")]
            public string? Name { get; set; }
            [JsonPropertyName("PackageFullName")]
            public string? PackageFullName { get; set; }
            [JsonPropertyName("PackageFamilyName")]
            public string? PackageFamilyName { get; set; }
            [JsonPropertyName("Publisher")]
            public string? Publisher { get; set; }
            [JsonPropertyName("InstallLocation")]
            public string? InstallLocation { get; set; }
            [JsonPropertyName("NonRemovable")]
            public bool NonRemovable { get; set; }
            [JsonPropertyName("IsFramework")]
            public bool IsFramework { get; set; }
        }

        public class ExportEntry
        {
            public string? PackageFullName { get; set; }
            public string? PackageFamilyName { get; set; }
            public string? Name { get; set; }
            public string? Publisher { get; set; }
            public string? InstallLocation { get; set; }
            public string? Category { get; set; }
        }
    }
}
