using System;

namespace WinTweaker.Models
{
    /// <summary>
    /// Navigation parameter for PowerPlanDetailsPage (Guid + Name).
    /// </summary>
    public sealed class PowerPlanNavigationArgs
    {
        public Guid Guid { get; set; }
        public string Name { get; set; } = string.Empty;
    }
}
