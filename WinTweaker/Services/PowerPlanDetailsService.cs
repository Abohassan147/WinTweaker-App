using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Fetches and parses power plan details via powercfg /query, and infers impact (Performance/Battery/Heat/Noise).
    /// </summary>
    public sealed class PowerPlanDetailsService
    {
        private static readonly Regex GuidRegex = new Regex(
            @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);
        private static readonly Regex HexValueRegex = new Regex(@"^0x([0-9a-fA-F]{1,8})$", RegexOptions.Compiled);
        private static readonly Regex PossibleIndexRegex = new Regex(@"^[0-9]{3}$", RegexOptions.Compiled);

        /// <summary>
        /// Gets display item with description and impact levels for the list page (inferred from plan name).
        /// </summary>
        public PowerPlanDisplayItem GetDisplayItem(PowerPlanInfo plan, Func<string, string> getString)
        {
            var inferenceName = GetInferenceName(plan.Guid, plan.Name);
            InferImpact(inferenceName, out var perf, out var battery, out var heat, out var noise);
            var description = GetShortDescriptionKey(inferenceName);
            return new PowerPlanDisplayItem
            {
                Guid = plan.Guid,
                Name = plan.Name,
                Description = getString(description),
                IsActive = plan.IsActive,
                PerformanceLevel = perf,
                BatteryLevel = battery,
                HeatLevel = heat,
                NoiseLevel = noise,
                SetActiveButtonText = plan.IsActive ? getString("PowerPlan_Btn_Active") : getString("PowerPlan_Btn_SetActive"),
                CanSetActive = !plan.IsActive
            };
        }

        /// <summary>
        /// Gets full details for the details page: runs powercfg /query and parses settings; always fills impact (inferred if needed).
        /// </summary>
        public PowerPlanDetailsInfo GetDetails(Guid schemeGuid, string planName, bool isActive, Func<string, string> getString)
        {
            var inferenceName = GetInferenceName(schemeGuid, planName);
            InferImpact(inferenceName, out var perf, out var battery, out var heat, out var noise);
            var explanationKey = GetImpactExplanationKey(inferenceName);
            var settings = ParseQueryOutput(schemeGuid, getString);

            return new PowerPlanDetailsInfo
            {
                Guid = schemeGuid,
                Name = planName,
                IsActive = isActive,
                PerformanceLevel = perf,
                BatteryLevel = battery,
                HeatLevel = heat,
                NoiseLevel = noise,
                ImpactExplanation = getString(explanationKey),
                Settings = settings
            };
        }

        /// <summary>
        /// The built-in schemes have fixed GUIDs on every Windows language, so they are recognised by GUID; only custom
        /// plans fall back to (English) name matching.
        /// </summary>
        private static string? GetInferenceName(Guid schemeGuid, string? planName)
        {
            return schemeGuid.ToString("D").ToLowerInvariant() switch
            {
                "381b4222-f694-41f0-9685-ff5bb260df2e" => "balanced",
                "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => "high performance",
                "a1841308-3541-4fab-bc81-f71556f20b4a" => "power saver",
                "e9a42b02-d5df-448d-aa00-03f14749eb61" => "ultimate performance",
                _ => planName
            };
        }

        private static void InferImpact(string? name, out string perf, out string battery, out string heat, out string noise)
        {
            perf = "Medium";
            battery = "Medium";
            heat = "Medium";
            noise = "Medium";

            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var lower = name.ToLowerInvariant();

            if (lower.Contains("high performance") || lower.Contains("ultimate performance") || lower.Contains("performance"))
            {
                perf = "High";
                battery = "Low";
                heat = "High";
                noise = "High";
                return;
            }

            if (lower.Contains("power saver") || lower.Contains("power save") || lower.Contains("battery") || lower.Contains("saver"))
            {
                perf = "Low";
                battery = "High";
                heat = "Low";
                noise = "Low";
                return;
            }

            if (lower.Contains("balanced"))
            {
                perf = "Medium";
                battery = "Medium";
                heat = "Medium";
                noise = "Medium";
            }
        }

        private static string GetShortDescriptionKey(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "PowerPlan_Desc_Custom";
            var lower = name.ToLowerInvariant();
            if (lower.Contains("high performance") || lower.Contains("ultimate") || lower.Contains("performance"))
                return "PowerPlan_Desc_HighPerformance";
            if (lower.Contains("power saver") || lower.Contains("power save") || lower.Contains("battery") || lower.Contains("saver"))
                return "PowerPlan_Desc_PowerSaver";
            if (lower.Contains("balanced"))
                return "PowerPlan_Desc_Balanced";
            return "PowerPlan_Desc_Custom";
        }

        private static string GetImpactExplanationKey(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "PowerPlan_Impact_Custom";
            var lower = name.ToLowerInvariant();
            if (lower.Contains("high performance") || lower.Contains("ultimate") || lower.Contains("performance"))
                return "PowerPlan_Impact_HighPerformance";
            if (lower.Contains("power saver") || lower.Contains("battery") || lower.Contains("saver"))
                return "PowerPlan_Impact_PowerSaver";
            if (lower.Contains("balanced"))
                return "PowerPlan_Impact_Balanced";
            return "PowerPlan_Impact_Custom";
        }

        // Well-known power setting GUIDs (identical on every Windows language).
        private static readonly Guid SettingCoolingPolicy = new Guid("94d3a615-a899-4ac5-ae2b-e4d8f634367f");

        /// <summary>Idle timeouts. powercfg reports these in SECONDS (0 = never).</summary>
        private static readonly HashSet<Guid> TimeoutSettingGuids = new HashSet<Guid>
        {
            new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da"), // STANDBYIDLE   - Sleep after
            new Guid("9d7815a6-7ee4-497e-8888-515a05f02364"), // HIBERNATEIDLE - Hibernate after
            new Guid("7bc4a2f9-d8fc-4469-b07b-33eb785aaca0"), // UNATTENDSLEEP - System unattended sleep timeout
            new Guid("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e"), // VIDEOIDLE     - Turn off display after
            new Guid("17aaa29b-8b43-4b94-aafe-35f64daaf1ee"), // VIDEODIM      - Dim display after
            new Guid("6738e2c4-e8a5-4a42-b16a-e040e769756e"), // DISKIDLE      - Turn off hard disk after
            new Guid("8ec4b3a5-6868-48c2-be75-4f3044be88a7")  // VIDEOCONLOCK  - Console lock display off timeout
        };

        /// <summary>Settings whose index is a percentage.</summary>
        private static readonly HashSet<Guid> PercentSettingGuids = new HashSet<Guid>
        {
            new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c"), // PROCTHROTTLEMIN - Minimum processor state
            new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec"), // PROCTHROTTLEMAX - Maximum processor state
            new Guid("aded5e82-b909-4619-9949-f5d71dac0bcb"), // Display brightness
            new Guid("f1fbfde2-a960-4165-9f88-50667911ce96"), // Dimmed display brightness
            new Guid("9a66d8d7-4ff7-4ef9-b5a2-5a326ca2a469"), // BATLEVELCRIT - Critical battery level
            new Guid("8183ba9a-e910-48da-8769-14ae6dc1170a"), // BATLEVELLOW  - Low battery level
            new Guid("f3c5027d-cd16-4930-aa6b-90db844a8f00"), // Reserve battery level
            new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4")  // Battery saver threshold
        };

        /// <summary>One "Power Setting GUID" block of the powercfg /query output.</summary>
        private sealed class SettingBlock
        {
            public Guid Guid;
            public string Name = string.Empty;
            /// <summary>Every "0x…" value in the block, in order. The last two are the current AC and DC indexes.</summary>
            public readonly List<uint> HexValues = new List<uint>();
            /// <summary>Possible setting index -> friendly name as printed by Windows (already in the system language).</summary>
            public readonly Dictionary<uint, string> FriendlyNames = new Dictionary<uint, string>();
        }

        /// <summary>
        /// Parses powercfg /query structurally so it works on any Windows display language:
        /// GUID lines are classified by indentation (scheme, subgroup, setting), the setting name is the text in
        /// parentheses after the GUID, and the last two "0x…" values of a setting block are the AC and DC indexes.
        /// No English label ("Power Setting GUID:", "Current AC Power Setting Index:") is relied on.
        /// </summary>
        private List<PowerPlanSettingEntry> ParseQueryOutput(Guid schemeGuid, Func<string, string> getString)
        {
            var notAvailable = getString("Status_NotAvailable");
            var results = new List<PowerPlanSettingEntry>();

            if (!TryRunPowerCfg("/query " + schemeGuid.ToString("D"), out var output))
            {
                results.Add(new PowerPlanSettingEntry
                {
                    Name = getString("PowerPlan_Setting_QueryFailed"),
                    Value = notAvailable,
                    Tooltip = getString("PowerPlan_Tip_QueryFailed")
                });
                return results;
            }

            foreach (var block in ParseSettingBlocks(output))
            {
                uint? acIndex = null;
                uint? dcIndex = null;
                var count = block.HexValues.Count;
                if (count >= 2)
                {
                    acIndex = block.HexValues[count - 2];
                    dcIndex = block.HexValues[count - 1];
                }
                else if (count == 1)
                {
                    acIndex = block.HexValues[0];
                }

                var displayValue = FormatSettingValue(block, acIndex, dcIndex, getString);
                var tooltip = (acIndex.HasValue || dcIndex.HasValue) ? null : getString("PowerPlan_Tip_ParseLimited");
                results.Add(new PowerPlanSettingEntry
                {
                    Name = block.Name,
                    Value = displayValue ?? notAvailable,
                    Tooltip = tooltip
                });
            }

            return results;
        }

        private static List<SettingBlock> ParseSettingBlocks(string output)
        {
            var blocks = new List<SettingBlock>();
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            var schemeSeen = false;
            int? subgroupIndent = null;
            SettingBlock? current = null;
            uint? pendingIndex = null;

            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var guidMatch = GuidRegex.Match(line);
                if (guidMatch.Success && Guid.TryParse(guidMatch.Value, out var guid))
                {
                    pendingIndex = null;

                    // First GUID line of the output is the scheme itself.
                    if (!schemeSeen)
                    {
                        schemeSeen = true;
                        continue;
                    }

                    var indent = line.Length - line.TrimStart().Length;

                    // The first GUID line after the scheme is a subgroup; anything indented deeper is a setting.
                    if (subgroupIndent == null || indent <= subgroupIndent.Value)
                    {
                        subgroupIndent ??= indent;
                        current = null;
                        continue;
                    }

                    current = new SettingBlock
                    {
                        Guid = guid,
                        Name = ExtractParenthesizedName(line, guidMatch.Index + guidMatch.Length) ?? guidMatch.Value
                    };
                    blocks.Add(current);
                    continue;
                }

                if (current == null)
                    continue;

                var lastColon = line.LastIndexOf(':');
                var value = (lastColon >= 0 ? line.Substring(lastColon + 1) : line).Trim();

                var hexMatch = HexValueRegex.Match(value);
                if (hexMatch.Success &&
                    uint.TryParse(hexMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                {
                    pendingIndex = null;
                    current.HexValues.Add(hex);
                    continue;
                }

                // "Possible Setting Index: 000" is followed by "Possible Setting Friendly Name: <text>".
                if (PossibleIndexRegex.IsMatch(value) &&
                    uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var possibleIndex))
                {
                    pendingIndex = possibleIndex;
                    continue;
                }

                if (pendingIndex.HasValue)
                {
                    var firstColon = line.IndexOf(':');
                    var friendly = (firstColon >= 0 ? line.Substring(firstColon + 1) : line).Trim();
                    if (friendly.Length > 0)
                        current.FriendlyNames[pendingIndex.Value] = friendly;
                    pendingIndex = null;
                }
            }

            return blocks;
        }

        /// <summary>Text between the first '(' after <paramref name="startIndex"/> and the LAST ')' of the line.</summary>
        private static string? ExtractParenthesizedName(string line, int startIndex)
        {
            if (startIndex < 0 || startIndex >= line.Length)
                return null;
            var open = line.IndexOf('(', startIndex);
            var close = line.LastIndexOf(')');
            if (open < 0 || close <= open)
                return null;
            var name = line.Substring(open + 1, close - open - 1).Trim();
            return name.Length > 0 ? name : null;
        }

        private static string? FormatSettingValue(SettingBlock block, uint? ac, uint? dc, Func<string, string> getString)
        {
            var idx = ac ?? dc;
            if (!idx.HasValue)
                return null;

            var value = idx.Value;

            // Idle timeouts are stored in SECONDS (0 = never). 1800 -> 30 min, 18000 -> 5 h.
            if (TimeoutSettingGuids.Contains(block.Guid))
            {
                if (value == 0 || value == uint.MaxValue)
                    return getString("PowerPlan_Value_Never");
                return FormatSeconds(value);
            }

            if (PercentSettingGuids.Contains(block.Guid))
                return value.ToString(CultureInfo.InvariantCulture) + "%";

            // System cooling policy: 0 = Passive, 1 = Active.
            if (block.Guid == SettingCoolingPolicy)
                return value == 1 ? getString("PowerPlan_Value_CoolingActive") : getString("PowerPlan_Value_CoolingPassive");

            // Enumerated settings (hybrid sleep, wake timers, PCIe ASPM, ...): show the name Windows itself prints.
            if (block.FriendlyNames.TryGetValue(value, out var friendly) && !string.IsNullOrWhiteSpace(friendly))
                return friendly;

            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatSeconds(uint seconds)
        {
            if (seconds < 60)
                return seconds.ToString(CultureInfo.InvariantCulture) + " s";

            var minutes = seconds / 60d;
            if (minutes <= 240)
                return minutes.ToString("0.#", CultureInfo.InvariantCulture) + " min";

            return (minutes / 60d).ToString("0.#", CultureInfo.InvariantCulture) + " h";
        }

        private static readonly TimeSpan PowerCfgTimeout = TimeSpan.FromSeconds(30);

        private static bool TryRunPowerCfg(string arguments, out string output)
        {
            output = string.Empty;
            try
            {
                var exe = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
                if (!File.Exists(exe))
                    exe = "powercfg.exe";

                // powercfg writes in the OEM (console) code page.
                var oem = ProcessRunner.GetOemEncoding();
                var startInfo = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments,
                    StandardOutputEncoding = oem,
                    StandardErrorEncoding = oem
                };

                // Reads stdout/stderr concurrently, enforces the timeout and kills the process tree when it expires.
                var result = ProcessRunner.Run(startInfo, PowerCfgTimeout);
                if (!result.Started || result.TimedOut || result.Canceled)
                    return false;

                output = string.IsNullOrWhiteSpace(result.StdOut) ? result.StdErr : result.StdOut;
                return result.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
