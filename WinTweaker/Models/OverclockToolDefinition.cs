using System;
using System.Collections.Generic;
using WinTweaker.Models;

namespace WinTweaker.Models
{
    public enum OverclockToolActionType
    {
        OpenUrl,
        OpenExeIfInstalledElseUrl
    }

    public enum OverclockToolCategory
    {
        CPU,
        GPU,
        Monitoring,
        StressTest
    }

    /// <summary>
    /// Definition for an overclock/helper tool shown on the Overclocking Helper page.
    /// Visibility is controlled by ShowWhen( HardwareProfile ).
    /// </summary>
    public sealed class OverclockToolDefinition
    {
        public string Id { get; set; } = string.Empty;
        /// <summary>RESX key for display title (e.g. Overclock_CPU_Intel_Title).</summary>
        public string TitleKey { get; set; } = string.Empty;
        /// <summary>RESX key for description (e.g. Overclock_CPU_Intel_Desc).</summary>
        public string DescriptionKey { get; set; } = string.Empty;
        /// <summary>Optional RESX key for open button (e.g. Btn_OpenIntelXTU).</summary>
        public string? OpenButtonKey { get; set; }
        public OverclockToolCategory Category { get; set; }
        public OverclockToolActionType ActionType { get; set; }
        public string? Url { get; set; }
        public List<string> OptionalExeCandidates { get; set; } = new();
        /// <summary>When true, this tool is shown for the current hardware.</summary>
        public Func<HardwareProfile, bool>? ShowWhen { get; set; }
    }
}
