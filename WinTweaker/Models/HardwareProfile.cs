namespace WinTweaker.Models
{
    /// <summary>
    /// Hardware snapshot for overclock/helper tool filtering (CPU + GPU vendor/name and GPU sub-vendor/brand).
    /// </summary>
    public sealed class HardwareProfile
    {
        public string? CpuVendor { get; set; }
        public string? CpuName { get; set; }
        public string? GpuVendor { get; set; }
        public string? GpuName { get; set; }
        /// <summary>GPU board partner / brand from SUBSYS (e.g. ASUS, MSI, GIGABYTE).</summary>
        public string? GpuSubVendorName { get; set; }
    }
}
