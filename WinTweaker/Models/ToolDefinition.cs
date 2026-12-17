using System;

namespace WinTweaker.Models
{
    /// <summary>
    /// Definition of an external tool that can be installed (winget), opened, and tracked.
    /// </summary>
    public sealed class ToolDefinition
    {
        /// <summary>Unique key for this tool (e.g. SystemInformer, BCUninstaller, BleachBit).</summary>
        public string ToolKey { get; set; } = string.Empty;

        /// <summary>RESX key for display name.</summary>
        public string DisplayNameKey { get; set; } = string.Empty;

        /// <summary>RESX key for short description.</summary>
        public string DescriptionKey { get; set; } = string.Empty;

        /// <summary>RESX key for overlay tips when tool is running.</summary>
        public string TipsKey { get; set; } = string.Empty;

        /// <summary>Winget package id (e.g. WinsiderSS.SystemInformer).</summary>
        public string WingetId { get; set; } = string.Empty;

        /// <summary>Known install paths to check for exe (e.g. %ProgramFiles%\System Informer\systeminformer.exe).</summary>
        public string[] DetectPaths { get; set; } = Array.Empty<string>();

        /// <summary>Exe name for searching common install locations (e.g. systeminformer.exe).</summary>
        public string ExeName { get; set; } = string.Empty;

        /// <summary>Optional website URL for "Open Website" button.</summary>
        public string? WebsiteUrl { get; set; }

        /// <summary>Whether the tool typically requires admin (for future use).</summary>
        public bool RequiresAdmin { get; set; }

        /// <summary>Folder name under WinTweaker\Tools for --location install (e.g. "SystemInformer").</summary>
        public string InstallFolderName { get; set; } = string.Empty;

        /// <summary>RESX key for risk level: Tool_Risk_Safe or Tool_Risk_Advanced.</summary>
        public string RiskLevelKey { get; set; } = "Tool_Risk_Safe";

        /// <summary>
        /// True when opening the tool downloads and executes a script from the internet (e.g. WinUtil).
        /// The UI must get explicit user consent before launching such a tool.
        /// </summary>
        public bool RequiresRemoteScriptConsent { get; set; }
    }
}
