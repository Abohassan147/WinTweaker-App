using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Safely detects basic system information using minimal, built-in APIs.
    /// More advanced detection will be added in later phases.
    /// </summary>
    public class SystemDetectionService
    {
        private static readonly object CacheGate = new object();
        private static MachineProfile? _cachedProfile;
        private static Task<MachineProfile>? _detectionTask;

        /// <summary>
        /// Returns the machine profile, running the (slow, WMI-heavy) detection once on a worker thread and caching the
        /// result for the lifetime of the process. Safe to call from any thread; concurrent callers share one detection.
        /// </summary>
        public static Task<MachineProfile> GetMachineProfileAsync()
        {
            lock (CacheGate)
            {
                if (_cachedProfile != null)
                    return Task.FromResult(_cachedProfile);

                if (_detectionTask == null || _detectionTask.IsFaulted || _detectionTask.IsCanceled)
                {
                    _detectionTask = Task.Run(() =>
                    {
                        var profile = DetectMachineProfileCore();
                        lock (CacheGate)
                        {
                            _cachedProfile = profile;
                        }
                        return profile;
                    });
                }

                return _detectionTask;
            }
        }

        /// <summary>Drops the cached profile so the next call detects again (e.g. after hardware/firmware changes).</summary>
        public static void InvalidateCache()
        {
            lock (CacheGate)
            {
                _cachedProfile = null;
                _detectionTask = null;
            }
        }

        /// <summary>
        /// Returns the cached machine profile when available; otherwise runs detection on the calling thread and caches it.
        /// Prefer <see cref="GetMachineProfileAsync"/> from UI code.
        /// </summary>
        public MachineProfile DetectMachineProfile()
        {
            Task<MachineProfile>? pending;
            MachineProfile? cached;
            lock (CacheGate)
            {
                cached = _cachedProfile;
                pending = _detectionTask;
            }

            if (cached != null)
            {
                // Hardware facts are cached for the process lifetime; free disk space is cheap and changes, so refresh it.
                DetectSystemDrive(cached);
                return cached;
            }

            // A background detection is already running on a worker thread: wait for it instead of detecting twice.
            if (pending != null && !pending.IsFaulted && !pending.IsCanceled)
            {
                try
                {
                    return pending.GetAwaiter().GetResult();
                }
                catch
                {
                    // Fall through to a direct detection.
                }
            }

            var profile = DetectMachineProfileCore();
            lock (CacheGate)
            {
                _cachedProfile ??= profile;
                return _cachedProfile;
            }
        }

        private static MachineProfile DetectMachineProfileCore()
        {
            var profile = new MachineProfile
            {
                // OS info filled from WindowsVersionService (registry) in DetectOs

                // Placeholders for advanced values
                MemoryType = "Unknown",
                MemorySpeedMhz = null,
                SystemDriveType = "Unknown",
                HasTpm = null,
                TpmVersion = null,
                IsSecureBootEnabled = null,
                IsUefiBoot = null
            };

            DetectOs(profile);
            DetectCpu(profile);
            DetectCores(profile);
            DetectMemory(profile);
            DetectSystemDrive(profile);
            DetectTpm(profile);
            DetectSecureBoot(profile);
            DetectUefi(profile);
            DetectGpu(profile);
            DetectSystemManufacturer(profile);

            return profile;
        }

        private static void DetectOs(MachineProfile profile)
        {
            var info = WindowsVersionService.GetWindowsInfo();
            profile.OperatingSystemName = info.IsWindows11 ? "Windows 11" : "Windows 10";
            profile.OperatingSystemProductName = info.ProductName;
            profile.OperatingSystemBuild = info.Build;
            profile.OperatingSystemUBR = info.UBR;
            profile.OperatingSystemDisplayVersion = info.DisplayVersion;
            profile.IsWindows11 = info.IsWindows11;
            if (info.Build > 0)
            {
                var rev = info.UBR ?? 0;
                profile.OperatingSystemVersion = rev > 0
                    ? new Version(10, 0, info.Build, rev)
                    : new Version(10, 0, info.Build);
            }
            else
            {
                profile.OperatingSystemVersion = Environment.OSVersion.Version;
            }
        }

        private static void DetectCpu(MachineProfile profile)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                profile.CpuName = key?.GetValue("ProcessorNameString") as string;
                profile.CpuVendor = key?.GetValue("VendorIdentifier") as string;
            }
            catch
            {
                // TODO: Consider adding alternative CPU detection if registry access fails.
            }
        }

        private static void DetectCores(MachineProfile profile)
        {
            try
            {
                // Logical cores are reliably available.
                profile.LogicalCoreCount = Environment.ProcessorCount;

                // Try to get a more accurate physical core count via WMI if available.
                var physicalCores = TryGetPhysicalCoreCountFromWmi();
                profile.PhysicalCoreCount = physicalCores > 0 ? physicalCores : profile.LogicalCoreCount;
            }
            catch
            {
                // Leave defaults if detection fails.
            }
        }

        private static int TryGetPhysicalCoreCountFromWmi()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT NumberOfCores FROM Win32_Processor");
                var results = searcher.Get();

                var totalCores = 0;
                foreach (ManagementObject obj in results)
                {
                    try
                    {
                        var value = obj["NumberOfCores"];
                        if (value is uint u)
                        {
                            totalCores += (int)u;
                        }
                        else if (value is int i)
                        {
                            totalCores += i;
                        }
                    }
                    catch
                    {
                        // Ignore individual item failures.
                    }
                }

                return totalCores;
            }
            catch
            {
                return 0;
            }
        }

        private static void DetectMemory(MachineProfile profile)
        {
            try
            {
                var status = new MEMORYSTATUSEX
                {
                    dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX))
                };

                if (GlobalMemoryStatusEx(ref status))
                {
                    var totalBytes = (double)status.ullTotalPhys;
                    var totalGb = totalBytes / 1024d / 1024d / 1024d;
                    profile.TotalMemoryGb = Math.Round(totalGb, 2);
                }
            }
            catch
            {
                // Fallback: try WMI total from Win32_PhysicalMemory below.
            }

            try
            {
                DetectMemoryWmi(profile);
            }
            catch
            {
                // WMI optional; type/speed/slots remain null.
            }
        }

        private static void DetectMemoryWmi(MachineProfile profile)
        {
            // Win32_PhysicalMemory: Capacity, Speed, SMBIOSMemoryType
            using (var searcher = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
            using (var results = searcher.Get())
            {
                var sticks = new List<ManagementObject>();
                foreach (ManagementObject obj in results)
                    sticks.Add(obj);
                profile.SlotsUsed = sticks.Count > 0 ? sticks.Count : null;

                ulong totalBytesWmi = 0;
                int? speedMhz = null;
                int? smbiosType = null;

                foreach (var obj in sticks)
                {
                    try
                    {
                        if (obj["Capacity"] is ulong cap)
                            totalBytesWmi += cap;
                        // ConfiguredClockSpeed is the speed the memory really runs at (e.g. 3600 with XMP);
                        // "Speed" is only the stick's basic rating (e.g. 2667).
                        if (speedMhz == null)
                        {
                            var configured = obj["ConfiguredClockSpeed"] != null ? Convert.ToInt32(obj["ConfiguredClockSpeed"]) : 0;
                            var rated = obj["Speed"] != null ? Convert.ToInt32(obj["Speed"]) : 0;
                            if (configured > 0) speedMhz = configured;
                            else if (rated > 0) speedMhz = rated;
                        }
                        // WMI hands this over as UInt32 (not UInt16), so convert instead of pattern-matching a type.
                        if (smbiosType == null && obj["SMBIOSMemoryType"] != null)
                        {
                            var t = Convert.ToInt32(obj["SMBIOSMemoryType"]);
                            if (t > 0) smbiosType = t;
                        }
                    }
                    catch
                    {
                        // Ignore per-item failures.
                    }
                }

                if (totalBytesWmi > 0) // installed sticks (e.g. 64 GB), not the slightly smaller amount Windows can use
                {
                    profile.TotalMemoryGb = Math.Round(totalBytesWmi / 1024d / 1024d / 1024d, 2);
                }

                if (speedMhz.HasValue && speedMhz.Value > 0)
                    profile.MemorySpeedMhz = speedMhz;

                if (smbiosType.HasValue)
                    profile.MemoryType = MapSmbiosMemoryType(smbiosType.Value) ?? profile.MemoryType;
            }

            // Win32_PhysicalMemoryArray: MemoryDevices = max slots per array
            try
            {
                using var arraySearcher = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
                using var arrayResults = arraySearcher.Get();
                var total = 0;
                foreach (ManagementObject obj in arrayResults)
                {
                    try
                    {
                        // UInt16 in WMI; convert instead of matching one exact type.
                        if (obj["MemoryDevices"] != null)
                            total += Convert.ToInt32(obj["MemoryDevices"]);
                    }
                    catch
                    {
                        // Ignore.
                    }
                }
                if (total > 0)
                    profile.SlotsTotal = total;
            }
            catch
            {
                // Slots total optional.
            }
        }

        private static string? MapSmbiosMemoryType(int smbiosType)
        {
            // SMBIOS spec, Memory Device (Type 17) - Memory Type field (Win32_PhysicalMemory.SMBIOSMemoryType).
            return smbiosType switch
            {
                1 or 2 => null, // Other / Unknown
                18 => "DDR",
                19 => "DDR2",
                20 => "DDR2 FB-DIMM",
                24 => "DDR3",
                25 => "FBD2",
                26 => "DDR4",
                27 => "LPDDR",
                28 => "LPDDR2",
                29 => "LPDDR3",
                30 => "LPDDR4",
                34 => "DDR5",
                35 => "LPDDR5",
                _ => smbiosType > 0 ? $"Type {smbiosType}" : null
            };
        }

        private static void DetectSystemDrive(MachineProfile profile)
        {
            try
            {
                var rootPath = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                var systemDrive = new DriveInfo(rootPath);

                profile.SystemDriveTotalBytes = systemDrive.TotalSize;
                profile.SystemDriveFreeBytes = systemDrive.AvailableFreeSpace;

                // Keep drive type as a safe placeholder for now.
                profile.SystemDriveType = "Unknown";
            }
            catch
            {
                // Leave system drive properties as null if detection fails.
            }

            try
            {
                // Build a fresh list and swap it in, so a reader of the (cached, shared) profile never sees a
                // half-filled list.
                var drives = new List<DetectedDriveInfo>();

                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drive.IsReady)
                        {
                            continue;
                        }

                        drives.Add(new DetectedDriveInfo
                        {
                            Name = drive.Name,
                            TotalBytes = drive.TotalSize,
                            FreeBytes = drive.AvailableFreeSpace,
                            DriveFormat = drive.DriveFormat,
                            DriveType = drive.DriveType.ToString()
                        });
                    }
                    catch
                    {
                        // Skip a drive that became unavailable while reading it.
                    }
                }

                profile.Drives = drives;
            }
            catch
            {
                // If drive enumeration fails, leave the list empty.
            }
        }

        private static void DetectTpm(MachineProfile profile)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(
                    @"root\CIMV2\Security\MicrosoftTpm",
                    "SELECT * FROM Win32_Tpm");

                var results = searcher.Get();
                var any = false;
                string? specVersion = null;

                foreach (ManagementObject obj in results)
                {
                    if (obj is null)
                    {
                        continue;
                    }

                    any = true;

                    try
                    {
                        var value = obj["SpecVersion"];
                        if (value is string s && !string.IsNullOrWhiteSpace(s))
                        {
                            specVersion ??= s;
                        }
                        else if (value is string[] arr && arr.Length > 0)
                        {
                            specVersion ??= string.Join(", ", arr);
                        }
                    }
                    catch
                    {
                        // Ignore individual item failures.
                    }
                }

                if (any)
                {
                    profile.HasTpm = true;
                    if (!string.IsNullOrWhiteSpace(specVersion))
                    {
                        // SpecVersion looks like "2.0, 0, 1.38" (version, level, revision); people only know "2.0".
                        profile.TpmVersion = specVersion.Split(',')[0].Trim();
                    }
                }
                else
                {
                    profile.HasTpm = false;
                }
            }
            catch
            {
                // Leave TPM fields as null if detection fails.
            }
        }

        private static void DetectSecureBoot(MachineProfile profile)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
                var value = key?.GetValue("UEFISecureBootEnabled");
                if (value is null)
                {
                    return;
                }

                int intValue;
                try
                {
                    intValue = Convert.ToInt32(value);
                }
                catch
                {
                    return;
                }

                profile.IsSecureBootEnabled = intValue switch
                {
                    1 => true,
                    0 => false,
                    _ => null
                };
            }
            catch
            {
                // Leave IsSecureBootEnabled as null if detection fails.
            }
        }

        private static void DetectUefi(MachineProfile profile)
        {
            try
            {
                if (GetFirmwareType(out var firmwareType))
                {
                    profile.IsUefiBoot = firmwareType switch
                    {
                        FirmwareType.Uefi => true,
                        FirmwareType.Bios => false,
                        _ => null
                    };
                }
            }
            catch
            {
                // Leave IsUefiBoot as null if detection fails.
            }
        }

        private static void DetectGpu(MachineProfile profile)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility FROM Win32_VideoController");
                var results = searcher.Get();

                foreach (ManagementObject obj in results)
                {
                    try
                    {
                        var name = obj["Name"] as string;
                        var vendor = obj["AdapterCompatibility"] as string;

                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            profile.GpuName ??= name;
                        }

                        if (!string.IsNullOrWhiteSpace(vendor))
                        {
                            profile.GpuVendor ??= vendor;
                        }

                        if (!string.IsNullOrWhiteSpace(profile.GpuName) &&
                            !string.IsNullOrWhiteSpace(profile.GpuVendor))
                        {
                            break;
                        }
                    }
                    catch
                    {
                        // Ignore single GPU entry failures.
                    }
                }
            }
            catch
            {
                // GPU information is optional; leave null on failure.
            }
        }

        private static void DetectSystemManufacturer(MachineProfile profile)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
                var results = searcher.Get();

                foreach (ManagementObject obj in results)
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(profile.SystemManufacturer))
                        {
                            profile.SystemManufacturer = obj["Manufacturer"] as string;
                        }

                        if (string.IsNullOrWhiteSpace(profile.SystemProductName))
                        {
                            profile.SystemProductName = obj["Model"] as string;
                        }

                        if (!string.IsNullOrWhiteSpace(profile.SystemManufacturer) &&
                            !string.IsNullOrWhiteSpace(profile.SystemProductName))
                        {
                            break;
                        }
                    }
                    catch
                    {
                        // Ignore individual failures.
                    }
                }
            }
            catch
            {
                // OEM information is optional; leave null on failure.
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        private enum FirmwareType
        {
            Unknown = 0,
            Bios = 1,
            Uefi = 2,
            Max = 3
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFirmwareType(out FirmwareType firmwareType);
    }
}

