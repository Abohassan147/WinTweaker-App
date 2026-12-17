using System;
using System.Collections.Generic;

namespace WinTweaker.Models
{
    public class LivePerformanceSnapshot
    {
        // CPU
        public double? CpuUsagePercent { get; set; }
        public double? CpuTemperatureC { get; set; }
        public double? CpuClockMHz { get; set; }
        public double? CpuFanRpm { get; set; }

        // GPU
        public double? GpuUsagePercent { get; set; }
        public double? GpuTemperatureC { get; set; }
        public double? GpuClockMHz { get; set; }
        public double? GpuFanRpm { get; set; }

        // RAM
        public double? RamUsagePercent { get; set; }
        public long? RamUsedBytes { get; set; }
        public long? RamTotalBytes { get; set; }

        // Network
        public double? NetworkDownloadBytesPerSec { get; set; }
        public double? NetworkUploadBytesPerSec { get; set; }
        public string? NetworkTopProcessName { get; set; }

        // Storage
        public List<StorageDriveSnapshot> Drives { get; set; } = new List<StorageDriveSnapshot>();
    }

    public class StorageDriveSnapshot
    {
        public string Name { get; set; } = string.Empty;
        public long TotalBytes { get; set; }
        public long UsedBytes { get; set; }
    }
}

