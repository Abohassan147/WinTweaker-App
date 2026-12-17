using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Controls;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    /// <summary>Less common tools, kept out of the main menu so it stays short.</summary>
    public sealed partial class MorePage : Page
    {
        public MorePage()
        {
            InitializeComponent();
            Loaded += MorePage_Loaded;
        }

        private void MorePage_Loaded(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            TitleText.Text = loc["More_Title"];
            SubtitleText.Text = loc["More_Subtitle"];
            PageInfo.Title = TitleText.Text;
            PageInfo.Text = loc["More_Help"];

            if (CardsPanel.Children.Count > 0)
                return;
            CardsPanel.Children.Add(new NavCard("", "More_Power_Title", "More_Power_Desc", "PowerMode"));
            CardsPanel.Children.Add(new NavCard("", "More_Storage_Title", "More_Storage_Desc", "Storage"));
            CardsPanel.Children.Add(new NavCard("", "More_Gpu_Title", "More_Gpu_Desc", "Gpu"));
            CardsPanel.Children.Add(new NavCard("", "More_Network_Title", "More_Network_Desc", "Network"));
            CardsPanel.Children.Add(new NavCard("", "More_Tools_Title", "More_Tools_Desc", "Tools"));
            CardsPanel.Children.Add(new NavCard("", "More_Overclock_Title", "More_Overclock_Desc", "Overclock"));
            CardsPanel.Children.Add(new NavCard("", "More_History_Title", "More_History_Desc", "Advanced"));
        }
    }
}
