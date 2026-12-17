using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    public class PowerPlanService
    {
        public IReadOnlyList<PowerPlanInfo> GetPowerPlans()
        {
            var plans = new List<PowerPlanInfo>();

            if (!TryRunPowerCfg("/list", out var output))
            {
                return plans;
            }

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var guidRegex = new Regex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})",
                RegexOptions.Compiled);

            foreach (var line in lines)
            {
                try
                {
                    var match = guidRegex.Match(line);
                    if (!match.Success)
                    {
                        continue;
                    }

                    if (!Guid.TryParse(match.Value, out var guid))
                    {
                        continue;
                    }

                    // Locale-independent: everything after the GUID is "(<name>) [*]". The name ends at the LAST ')'
                    // so names that contain parentheses themselves are kept intact.
                    var rest = line.Substring(match.Index + match.Length);
                    string name = "Unknown";
                    var isActive = false;
                    var openParen = rest.IndexOf('(');
                    var closeParen = rest.LastIndexOf(')');
                    if (openParen >= 0 && closeParen > openParen)
                    {
                        name = rest.Substring(openParen + 1, closeParen - openParen - 1).Trim();
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            name = "Unknown";
                        }

                        // The active scheme is marked with '*' after the closing parenthesis.
                        isActive = rest.IndexOf('*', closeParen + 1) >= 0;
                    }
                    else
                    {
                        isActive = rest.Contains('*');
                    }

                    plans.Add(new PowerPlanInfo
                    {
                        Guid = guid,
                        Name = name,
                        IsActive = isActive
                    });
                }
                catch
                {
                    // Ignore malformed lines.
                }
            }

            return plans;
        }

        public bool SetActivePlan(Guid guid)
        {
            // powercfg wants the plain form (no braces); with "{...}" it answers "invalid parameters".
            var arg = "/setactive " + guid.ToString("D");
            return TryRunPowerCfg(arg, out _);
        }

        private static readonly TimeSpan PowerCfgTimeout = TimeSpan.FromSeconds(20);

        private static bool TryRunPowerCfg(string arguments, out string output)
        {
            output = string.Empty;

            try
            {
                var exe = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
                if (!File.Exists(exe))
                {
                    exe = "powercfg.exe";
                }

                // powercfg writes in the OEM (console) code page; decoding with it keeps non-ASCII plan names intact.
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
                {
                    return false;
                }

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

