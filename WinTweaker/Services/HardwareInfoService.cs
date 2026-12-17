using System;
using System.Collections.Generic;
using System.Management;
using System.Text.RegularExpressions;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Detects CPU/GPU vendor, name, and GPU sub-vendor (board partner) via WMI for overclock tool filtering.
    /// No external libraries; uses System.Management only.
    /// </summary>
    public static class HardwareInfoService
    {
        private static readonly Dictionary<string, string> GpuVendorIds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["10DE"] = "NVIDIA",
            ["1002"] = "AMD",
            ["8086"] = "Intel"
        };

        /// <summary>PCI subvendor ID (last 4 hex of SUBSYS) -> brand name.</summary>
        private static readonly Dictionary<string, string> GpuSubVendorIds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1043"] = "ASUS",
            ["1462"] = "MSI",
            ["1458"] = "GIGABYTE",
            ["3842"] = "EVGA",
            ["19DA"] = "ZOTAC",
            ["174B"] = "SAPPHIRE",
            ["1682"] = "XFX",
            ["17AF"] = "POWERCOLOR",
            ["1DA2"] = "ASRock",
            ["196E"] = "Club3D",
            ["148C"] = "PNY",
            ["7377"] = "Colorful",
            ["1569"] = "Palit",
            ["19F1"] = "ZOTAC",
            ["10B0"] = "GIGABYTE"  // alternate
        };

        public static HardwareProfile GetProfile()
        {
            var profile = new HardwareProfile();
            try
            {
                DetectCpu(profile);
                DetectGpu(profile);
            }
            catch
            {
                // Return partial profile on failure
            }
            return profile;
        }

        private static void DetectCpu(HardwareProfile profile)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name, Manufacturer FROM Win32_Processor");
                using var results = searcher.Get();
                foreach (ManagementObject obj in results)
                {
                    try
                    {
                        var name = obj["Name"]?.ToString()?.Trim();
                        var manufacturer = obj["Manufacturer"]?.ToString()?.Trim();
                        if (!string.IsNullOrEmpty(name))
                            profile.CpuName = name;
                        if (!string.IsNullOrEmpty(manufacturer))
                            profile.CpuVendor = NormalizeCpuVendor(manufacturer);
                        break;
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string NormalizeCpuVendor(string manufacturer)
        {
            var m = manufacturer.ToUpperInvariant();
            if (m.Contains("INTEL"))
                return "Intel";
            if (m.Contains("AMD") || m.Contains("AUTHENTIC"))
                return "AMD";
            return manufacturer;
        }

        private static void DetectGpu(HardwareProfile profile)
        {
            try
            {
                // Collect every adapter, then pick the best one: a discrete NVIDIA/AMD card wins over an Intel iGPU,
                // which wins over virtual/basic display adapters.
                string? bestName = null;
                string? bestVendor = null;
                string? bestSubVendor = null;
                var bestScore = int.MinValue;

                using var searcher = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController");
                using var results = searcher.Get();
                foreach (ManagementObject obj in results)
                {
                    try
                    {
                        using (obj)
                        {
                            var name = obj["Name"]?.ToString()?.Trim();
                            var pnpId = obj["PNPDeviceID"]?.ToString() ?? "";
                            if (string.IsNullOrEmpty(name))
                                continue;

                            string? vendor = null;
                            var venId = ParseVenId(pnpId);
                            if (!string.IsNullOrEmpty(venId) && GpuVendorIds.TryGetValue(venId, out var vendorName))
                                vendor = vendorName;

                            string? subVendor = null;
                            var subId = ParseSubVendorId(pnpId);
                            if (!string.IsNullOrEmpty(subId) && GpuSubVendorIds.TryGetValue(subId, out var subName))
                                subVendor = subName;

                            var score = ScoreAdapter(name, vendor, pnpId);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                bestName = name;
                                bestVendor = vendor;
                                bestSubVendor = subVendor;
                            }
                        }
                    }
                    catch { }
                }

                if (bestName != null)
                {
                    profile.GpuName = bestName;
                    profile.GpuVendor = bestVendor;
                    profile.GpuSubVendorName = bestSubVendor;
                }

                if (string.IsNullOrEmpty(profile.GpuVendor) && !string.IsNullOrEmpty(profile.GpuName))
                {
                    var n = profile.GpuName.ToUpperInvariant();
                    if (n.Contains("NVIDIA"))
                        profile.GpuVendor = "NVIDIA";
                    else if (n.Contains("AMD") || n.Contains("RADEON"))
                        profile.GpuVendor = "AMD";
                    else if (n.Contains("INTEL") || n.Contains("ARC"))
                        profile.GpuVendor = "Intel";
                }
            }
            catch { }
        }

        /// <summary>Extract VEN_xxxx from PNPDeviceID (e.g. PCI\VEN_10DE&... -> 10DE).</summary>
        private static string? ParseVenId(string pnpDeviceId)
        {
            if (string.IsNullOrEmpty(pnpDeviceId))
                return null;
            var m = Regex.Match(pnpDeviceId, @"VEN_([0-9A-Fa-f]{4})");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>Higher is better: discrete NVIDIA/AMD &gt; Intel Arc &gt; Intel iGPU &gt; unknown PCI adapter &gt; virtual/basic adapter.</summary>
        private static int ScoreAdapter(string name, string? vendor, string pnpDeviceId)
        {
            var upper = name.ToUpperInvariant();
            var isPci = pnpDeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase);

            if (upper.Contains("BASIC DISPLAY") || upper.Contains("BASIC RENDER") ||
                upper.Contains("REMOTE DISPLAY") || upper.Contains("VIRTUAL") ||
                upper.Contains("MIRROR") || upper.Contains("INDIRECT DISPLAY"))
            {
                return 0;
            }

            var score = isPci ? 10 : 5;

            if (string.Equals(vendor, "NVIDIA", StringComparison.OrdinalIgnoreCase) || upper.Contains("NVIDIA") || upper.Contains("GEFORCE"))
            {
                score += 100;
            }
            else if (string.Equals(vendor, "AMD", StringComparison.OrdinalIgnoreCase) || upper.Contains("RADEON") || upper.Contains("AMD"))
            {
                // "Radeon RX / PRO" are discrete; "Radeon(TM) Graphics" / "Vega" are integrated but still beat an Intel iGPU.
                score += (upper.Contains(" RX ") || upper.Contains(" PRO ") || upper.Contains("FIREPRO")) ? 100 : 80;
            }
            else if (string.Equals(vendor, "Intel", StringComparison.OrdinalIgnoreCase) || upper.Contains("INTEL"))
            {
                score += upper.Contains("ARC") ? 60 : 20;
            }

            return score;
        }

        /// <summary>
        /// Extract the subsystem VENDOR id from SUBSYS. The layout is SUBSYS_ssssvvvv: the first four hex digits are the
        /// subsystem (board) id and the LAST four are the subsystem vendor (e.g. SUBSYS_38971462 -> 1462 = MSI).
        /// </summary>
        private static string? ParseSubVendorId(string pnpDeviceId)
        {
            if (string.IsNullOrEmpty(pnpDeviceId))
                return null;
            var m = Regex.Match(pnpDeviceId, @"SUBSYS_([0-9A-Fa-f]{8})");
            if (!m.Success)
                return null;
            return m.Groups[1].Value.Substring(4, 4);
        }
    }
}
