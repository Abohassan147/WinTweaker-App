using System;

namespace WinTweaker.Models
{
    /// <summary>
    /// Represents a running external tool session for overlay and exit tracking.
    /// </summary>
    public sealed class ToolRunningSession
    {
        public ToolDefinition Tool { get; }
        public int ProcessId { get; }
        public DateTime StartTime { get; }
        public string? ExePath { get; }

        public ToolRunningSession(ToolDefinition tool, int processId, DateTime startTime, string? exePath)
        {
            Tool = tool;
            ProcessId = processId;
            StartTime = startTime;
            ExePath = exePath;
        }
    }
}
