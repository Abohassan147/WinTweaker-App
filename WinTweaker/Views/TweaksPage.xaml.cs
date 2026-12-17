using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WinTweaker.Controls;
using WinTweaker.Helpers;
using WinTweaker.Services;
using WinTweaker.Tweaks;

namespace WinTweaker.Views
{
    /// <summary>One section of improvements (speed / privacy / look). The section comes as navigation parameter.</summary>
    public sealed partial class TweaksPage : Page
    {
        private TweakCategory _category = TweakCategory.Speed;

        public TweaksPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is string s && Enum.TryParse<TweakCategory>(s, out var c))
                _category = c;
            Build();
        }

        private void Build()
        {
            var loc = LocalizationService.Instance;
            var name = _category.ToString();

            HeaderIcon.Glyph = _category switch
            {
                TweakCategory.Speed => "\uEC4A",
                TweakCategory.Privacy => "\uEA18",
                _ => "\uE790"
            };
            TitleText.Text = loc[$"Page_{name}_Title"];
            SubtitleText.Text = loc[$"Page_{name}_Subtitle"];
            PageInfo.Title = TitleText.Text;
            PageInfo.Text = loc[$"Page_{name}_Help"] + "\n\n" + loc["Page_Tweaks_UndoHelp"];

            ApplyRecommendedButton.Content = loc["Btn_ApplyRecommended"];
            AutomationProperties.SetAutomationId(ApplyRecommendedButton, "ApplyRecommended");
            RecommendedInfo.Title = loc["Btn_ApplyRecommended"];
            RecommendedInfo.Text = loc["Help_ApplyRecommended"];

            AdminBar.Title = loc["Admin_Bar_Title"];
            AdminBar.Message = loc["Admin_Bar_Text"];
            AdminButton.Content = loc["Admin_Restart_Button"];
            ExplorerBar.Title = loc["Explorer_Bar_Title"];
            ExplorerBar.Message = loc["Explorer_Bar_Text"];
            ExplorerButton.Content = loc["Explorer_Bar_Button"];

            CardsPanel.Children.Clear();
            var tweaks = TweakCatalog.For(_category).ToList();
            foreach (var t in tweaks)
            {
                var card = new TweakCard(t);
                card.Changed += Card_Changed;
                CardsPanel.Children.Add(card);
            }

            AdminBar.IsOpen = !AdminHelper.IsAdmin && tweaks.Any(t => t.NeedsAdmin);
            UpdateCount();
        }

        private void Card_Changed(object? sender, EventArgs e)
        {
            if (sender is TweakCard { Tweak.NeedsExplorerRestart: true })
                ExplorerBar.IsOpen = true;
            UpdateCount();
        }

        private void UpdateCount()
        {
            var loc = LocalizationService.Instance;
            var cards = CardsPanel.Children.OfType<TweakCard>().ToList();
            var on = cards.Count(c => c.Tweak != null && TweakEngine.IsOn(c.Tweak));
            CountText.Text = string.Format(loc["Page_Tweaks_Count"], on, cards.Count);

            var pending = cards.Count(c => c.Tweak is { Recommended: true } t && TweakEngine.CanApply(t) && !TweakEngine.IsOn(t));
            CountHint.Text = pending == 0 ? loc["Page_Tweaks_AllRecommendedOn"] : string.Format(loc["Page_Tweaks_RecommendedPending"], pending);
            ApplyRecommendedButton.IsEnabled = pending > 0;
        }

        private async void ApplyRecommendedButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var todo = CardsPanel.Children.OfType<TweakCard>()
                    .Where(c => c.Tweak is { Recommended: true } t && TweakEngine.CanApply(t) && !TweakEngine.IsOn(t))
                    .ToList();
                if (todo.Count == 0)
                    return;

                ApplyRecommendedButton.IsEnabled = false;
                var tweaks = todo.Select(c => c.Tweak!).ToList();
                await Task.Run(() => TweakEngine.ApplyMany(tweaks, true));

                foreach (var c in CardsPanel.Children.OfType<TweakCard>())
                    c.RefreshState();
                if (tweaks.Any(t => t.NeedsExplorerRestart))
                    ExplorerBar.IsOpen = true;
            }
            catch
            {
                // State is re-read below either way.
            }
            finally
            {
                UpdateCount();
            }
        }

        private void AdminButton_Click(object sender, RoutedEventArgs e) => AdminHelper.RestartAsAdmin();

        private async void ExplorerButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ExplorerButton.IsEnabled = false;
                await Task.Run(TweakEngine.RestartExplorer);
                ExplorerBar.IsOpen = false;
            }
            catch
            {
            }
            finally
            {
                ExplorerButton.IsEnabled = true;
            }
        }
    }
}
