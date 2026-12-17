using WinTweaker.Models;

namespace WinTweaker.ViewModels
{
    /// <summary>
    /// Display item for one overclock tool card. Holds resolved title/description and the definition for launch.
    /// </summary>
    public sealed class ToolCardVm
    {
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string CategoryDisplay { get; set; } = string.Empty;
        public string OpenButtonText { get; set; } = string.Empty;
        public OverclockToolDefinition Definition { get; set; } = null!;
    }
}
