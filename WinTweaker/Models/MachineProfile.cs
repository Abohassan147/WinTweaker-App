using System;
using System.Collections.Generic;

namespace WinTweaker.Models
{
    /// <summary>
    /// Foundational machine information used for compatibility and tweak safety.
    /// Detection is intentionally minimal in Phase 1.
    /// </summary>
    public class MachineProfile
    {
        // OS information (from registry; Windows 11 when Build >= 22000)
        public string? OperatingSystemName { get; set; }
        public Version? OperatingSystemVersion { get; set; }
        public string? OperatingSystemProductName { get; set; }
        public int OperatingSystemBuild { get; set; }
        public int? OperatingSystemUBR { get; set; }
        public string? OperatingSystemDisplayVersion { get; set; }
        public bool IsWindows11 { get; set; }

        // CPU information
        public string? CpuName { get; set; }
        public string? CpuVendor { get; set; }
        public int LogicalCoreCount { get; set; }
        public int PhysicalCoreCount { get; set; }

        // GPU information (Phase 1: basic name/vendor only)
        public string? GpuName { get; set; }
        public string? GpuVendor { get; set; }

        // System / OEM information (for vendor-specific helpers)
        public string? SystemManufacturer { get; set; }
        public string? SystemProductName { get; set; }

        // Memory information
        public double? TotalMemoryGb { get; set; }
        public string? MemoryType { get; set; }
        /// <summary>Speed in MHz from WMI (Win32_PhysicalMemory.Speed). Used as current/default when only one value is available.</summary>
        public int? MemorySpeedMhz { get; set; }
        /// <summary>Number of physical memory slots in use (sticks detected).</summary>
        public int? SlotsUsed { get; set; }
        /// <summary>Total number of memory slots (from Win32_PhysicalMemoryArray).</summary>
        public int? SlotsTotal { get; set; }

        // System drive information
        public long? SystemDriveTotalBytes { get; set; }
        public long? SystemDriveFreeBytes { get; set; }
        public string? SystemDriveType { get; set; }

        // Security / firmware
        public bool? HasTpm { get; set; }
        public string? TpmVersion { get; set; }
        public bool? IsSecureBootEnabled { get; set; }
        public bool? IsUefiBoot { get; set; }

        // Logical drives
        public List<DetectedDriveInfo> Drives { get; set; } = new List<DetectedDriveInfo>();
    }

    public class DetectedDriveInfo
    {
        public string Name { get; set; } = string.Empty;
        public long TotalBytes { get; set; }
        public long FreeBytes { get; set; }
        public string? DriveFormat { get; set; }
        public string? DriveType { get; set; }
    }
}

