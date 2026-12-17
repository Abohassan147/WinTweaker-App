using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Services;

namespace WinTweaker.Controls
{
    /// <summary>A big clickable card (icon + plain title + one line) that opens another page.</summary>
    public sealed partial class NavCard : UserControl
    {
        private readonly string _tag = string.Empty;

        public NavCard()
        {
            InitializeComponent();
        }

        /// <param name="glyph">Segoe Fluent Icons glyph.</param>
        /// <param name="titleKey">Resource key of the title.</param>
        /// <param name="descKey">Resource key of the one-line explanation.</param>
        /// <param name="tag">Route tag understood by MainWindow.NavigateToTag.</param>
        public NavCard(string glyph, string titleKey, string descKey, string tag) : this()
        {
            var loc = LocalizationService.Instance;
            _tag = tag;
            Icon.Glyph = glyph;
            Chevron.Glyph = loc.IsRightToLeft ? "" : ""; // points "forward" in the reading direction
            TitleText.Text = loc[titleKey];
            DescText.Text = loc[descKey];
            AutomationProperties.SetName(Root, TitleText.Text);
            AutomationProperties.SetAutomationId(Root, "Card_" + tag);
        }

        private void Root_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_tag))
                (App.MainWindowInstance as MainWindow)?.NavigateToTag(_tag);
        }
    }
}
