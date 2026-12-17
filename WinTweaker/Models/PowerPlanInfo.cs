using System;

namespace WinTweaker.Models
{
    public class PowerPlanInfo
    {
        public Guid Guid { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }
}

