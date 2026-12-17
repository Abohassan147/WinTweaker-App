using System;

namespace WinTweaker.Models
{
    public class RunningProcessInfo
    {
        public string Name { get; set; } = string.Empty;
        public int Id { get; set; }
        public long MemoryBytes { get; set; }
        public string Status { get; set; } = "Running";
    }
}

