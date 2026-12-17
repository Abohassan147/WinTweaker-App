using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Helpers;
using WinTweaker.Services;
using WinTweaker.Tweaks;

namespace WinTweaker.Controls
{
    /// <summary>One improvement: icon, plain title, one-line explanation, "?" help and an on/off switch.</summary>
    public sealed partial class TweakCard : UserControl
    {
        private TweakDefinition? _tweak;
        private bool _suppress;

        /// <summary>Raised after the switch changed something on the PC.</summary>
        public event EventHandler? Changed;

        public TweakDefinition? Tweak => _tweak;

        public TweakCard()
        {
            InitializeComponent();
        }

        public TweakCard(TweakDefinition tweak) : this()
        {
            Bind(tweak);
        }

        public void Bind(TweakDefinition tweak)
        {
            _tweak = tweak;
            var loc = LocalizationService.Instance;

            Icon.Glyph = tweak.Glyph;
            TitleText.Text = loc[tweak.TitleKey];
            DescText.Text = loc[tweak.DescKey];
            AutomationProperties.SetName(Toggle, TitleText.Text);
            AutomationProperties.SetAutomationId(Toggle, "Tweak_" + tweak.Id);
            Toggle.OnContent = loc["Tw_State_On"];
            Toggle.OffContent = loc["Tw_State_Off"];

            RecommendedText.Text = loc["Tw_Badge_Recommended"];
            RecommendedBadge.Visibility = tweak.Recommended ? Visibility.Visible : Visibility.Collapsed;

            var locked = !TweakEngine.CanApply(tweak);
            AdminText.Text = loc["Tw_Badge_Admin"];
            AdminBadge.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
            BadgeRow.Visibility = tweak.Recommended || locked ? Visibility.Visible : Visibility.Collapsed;

            // Help popup: plain explanation first, the technical name last for those who want it.
            var help = loc[tweak.HelpKey];
            if (tweak.NeedsExplorerRestart)
                help += "\n\n" + loc["Tw_Help_ExplorerRestart"];
            if (tweak.NeedsAdmin)
                help += "\n\n" + loc["Tw_Help_Admin"];
            if (!string.IsNullOrEmpty(tweak.TechnicalTerm))
                help += "\n\n" + loc["Tw_Help_TechLabel"] + " " + tweak.TechnicalTerm;
            Info.Title = TitleText.Text;
            Info.Text = help;

            RefreshState();
        }

        /// <summary>Re-reads the real state from Windows.</summary>
        public void RefreshState()
        {
            if (_tweak == null) return;
            _suppress = true;
            try
            {
                Toggle.IsOn = TweakEngine.IsOn(_tweak);
            }
            finally
            {
                _suppress = false;
            }
        }

        private async void Toggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppress || _tweak == null)
                return;

            var tweak = _tweak;
            var wanted = Toggle.IsOn;
            var loc = LocalizationService.Instance;

            try
            {
                if (!TweakEngine.CanApply(tweak))
                {
                    RefreshState();
                    var restart = await Dialogs.ConfirmAsync(this, loc["Admin_Needed_Title"], loc["Admin_Needed_Text"], loc["Admin_Restart_Button"], loc["Btn_Cancel"]);
                    if (restart)
                        AdminHelper.RestartAsAdmin();
                    return;
                }

                Toggle.IsEnabled = false;
                Busy.Visibility = Visibility.Visible;
                Busy.IsActive = true;
                Toggle.Opacity = 0.4;

                var result = await Task.Run(() => TweakEngine.Apply(tweak, wanted));

                RefreshState();
                if (result == TweakApplyResult.Ok)
                    Changed?.Invoke(this, EventArgs.Empty);
                else if (result == TweakApplyResult.BlockedByWindows)
                {
                    if (string.IsNullOrEmpty(tweak.ManualSettingsUri))
                    {
                        await Dialogs.ShowMessageAsync(this, loc["Tw_Blocked_Title"], loc["Tw_Blocked_Text"]);
                    }
                    else if (await Dialogs.ConfirmAsync(this, loc["Tw_Blocked_Title"], loc["Tw_Blocked_Text"] + "\n\n" + loc["Tw_Blocked_Manual"], loc["Tw_Blocked_OpenSettings"], loc["Btn_Cancel"]))
                    {
                        try
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tweak.ManualSettingsUri) { UseShellExecute = true });
                        }
                        catch
                        {
                            // Opening Windows Settings is a convenience only.
                        }
                    }
                }
                else if (result == TweakApplyResult.NeedsAdmin)
                    await Dialogs.ShowMessageAsync(this, loc["Admin_Needed_Title"], loc["Admin_Needed_Text"]);
                else
                    await Dialogs.ShowMessageAsync(this, loc["Tw_Failed_Title"], loc["Tw_Failed_Text"]);
            }
            catch
            {
                RefreshState();
            }
            finally
            {
                Busy.IsActive = false;
                Busy.Visibility = Visibility.Collapsed;
                Toggle.Opacity = 1;
                Toggle.IsEnabled = true;
            }
        }
    }
}
