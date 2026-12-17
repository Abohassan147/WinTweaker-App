using WinTweaker.Models;

namespace WinTweaker.Models
{
    public class StartupControlDisplayItem
    {
        public StartupControlDisplayItem(StartupControlItem item)
        {
            Item = item;
        }

        public StartupControlItem Item { get; }

        public bool IsSelected { get; set; }

        public string Name => Item.Name;
        public string Category => Item.Category.ToString();
        public string Recommendation => Item.Recommendation;
        public string Reason => Item.Reason;
        public string Source => Item.Source;

        public string StateText =>
            !Item.CanDisable
                ? "Read-only"
                : Item.IsEnabled
                    ? "Enabled"
                    : Item.WasDisabledByWinTweaker
                        ? "Disabled by WinTweaker"
                        : "Disabled";

        public string CanModifyText => Item.CanDisable ? "Can modify: Yes" : "Can modify: No";

        public string CommandLine =>
            string.IsNullOrWhiteSpace(Item.CommandOrPath)
                ? "Command/Path: Unknown"
                : $"Command/Path: {Item.CommandOrPath}";
    }
}

