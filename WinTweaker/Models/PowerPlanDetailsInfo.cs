using System;
using System.Collections.Generic;

namespace WinTweaker.Models
{
    /// <summary>
    /// Detailed power plan info for PowerPlanDetailsPage (from powercfg /query + inferred impact).
    /// </summary>
    public sealed class PowerPlanDetailsInfo
    {
        public Guid Guid { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        /// <summary>Expected impact levels: High, Medium, Low (localized key suffix).</summary>
        public string PerformanceLevel { get; set; } = "Medium";
        public string BatteryLevel { get; set; } = "Medium";
        public string HeatLevel { get; set; } = "Medium";
        public string NoiseLevel { get; set; } = "Medium";
        /// <summary>Short explanation of what this plan does (localized or fixed).</summary>
        public string ImpactExplanation { get; set; } = string.Empty;
        /// <summary>Raw settings: setting name -> display value (e.g. "Sleep timeout" -> "15 min" or "Not available").</summary>
        public IReadOnlyList<PowerPlanSettingEntry> Settings { get; set; } = Array.Empty<PowerPlanSettingEntry>();
    }

    public sealed class PowerPlanSettingEntry
    {
        public string Name { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string? Tooltip { get; set; }
    }
}
