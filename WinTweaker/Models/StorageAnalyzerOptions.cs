namespace WinTweaker.Models
{
    /// <summary>
    /// Options for storage analyzer scan: visibility and protected folders.
    /// </summary>
    public sealed class StorageAnalyzerOptions
    {
        /// <summary>Include hidden and system files/folders in listing and size.</summary>
        public bool IncludeHiddenAndSystem { get; set; }

        /// <summary>Skip known protected system folders (e.g. Windows, Program Files) to avoid long scans and access issues. Default true.</summary>
        public bool SkipProtectedFolders { get; set; } = true;
    }
}
