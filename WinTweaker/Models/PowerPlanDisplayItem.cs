using System;

namespace WinTweaker.Models
{
    /// <summary>
    /// Display model for a power plan card on PowerPlanManagerPage.
    /// </summary>
    public sealed class PowerPlanDisplayItem
    {
        public Guid Guid { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>Localized short description (performance/power trade-off).</summary>
        public string Description { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        /// <summary>Performance impact: High, Medium, Low (localized key suffix).</summary>
        public string PerformanceLevel { get; set; } = "Medium";
        public string BatteryLevel { get; set; } = "Medium";
        public string HeatLevel { get; set; } = "Medium";
        public string NoiseLevel { get; set; } = "Medium";
        /// <summary>Localized "Set Active" or "Active".</summary>
        public string SetActiveButtonText { get; set; } = string.Empty;
        public bool CanSetActive { get; set; }
    }
}
