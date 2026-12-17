namespace WinTweaker.Models
{
    /// <summary>
    /// Represents one Appx/UWP package from Get-AppxPackage.
    /// </summary>
    public class AppxPackageInfo
    {
        public string Name { get; set; } = string.Empty;
        public string PackageFullName { get; set; } = string.Empty;
        public string PackageFamilyName { get; set; } = string.Empty;
        public string Publisher { get; set; } = string.Empty;
        public string InstallLocation { get; set; } = string.Empty;
        public bool IsSystem { get; set; }
        public bool IsFramework { get; set; }
        public bool IsHidden { get; set; }
        /// <summary>Display category: "Safe to remove", "Optional", "Do not remove".</summary>
        public string Category { get; set; } = "Optional";
        /// <summary>Size in MB if available; 0 if unknown.</summary>
        public double SizeMb { get; set; }
    }
}
