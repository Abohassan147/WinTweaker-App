using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    /// <summary>One power mode shown in the list, described in plain words.</summary>
    public sealed class PowerPlanRow
    {
        public Guid Guid { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;
        public string ButtonText { get; set; } = string.Empty;
        public string ActiveText { get; set; } = string.Empty;
        public bool CanSetActive { get; set; }
        public Visibility ActiveBadgeVisibility { get; set; } = Visibility.Collapsed;
        public Visibility UseButtonVisibility { get; set; } = Visibility.Visible;

        /// <summary>The technical details (Windows "power plan" and its GUID) for the "?" button.</summary>
        public string TechnicalInfo { get; set; } = string.Empty;
    }

    public sealed partial class PowerPlanManagerPage : Page
    {
        // Identifiers of the power plans that ship with Windows (the same on every PC and in every language).
        private static readonly Guid BalancedPlan = new("381b4222-f694-41f0-9685-ff5bb260df2e");
        private static readonly Guid HighPerformancePlan = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        private static readonly Guid PowerSaverPlan = new("a1841308-3541-4fab-bc81-f71556f20b4a");
        private static readonly Guid UltimatePerformancePlan = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

        private readonly PowerPlanService _powerPlanService = new PowerPlanService();
        private bool _isBusy;

        public PowerPlanManagerPage()
        {
            InitializeComponent();
            Loaded += PowerPlanManagerPage_Loaded;
        }

        private async void PowerPlanManagerPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Show the list right away; the user should not have to press Refresh first.
            await RefreshWithBusyAsync();
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame != null && Frame.CanGoBack)
            {
                Frame.GoBack();
            }
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            BusyRing.IsActive = busy;
            RefreshPowerPlansButton.IsEnabled = !busy;
            PowerPlansListView.IsEnabled = !busy;
        }

        private async void RefreshPowerPlansButton_Click(object sender, RoutedEventArgs e)
        {
            await RefreshWithBusyAsync();
        }

        private async Task RefreshWithBusyAsync()
        {
            if (_isBusy)
                return;

            SetBusy(true);
            PowerPlansSummaryText.Text = LocalizationService.Instance["Power_Loading"];
            try
            {
                await RefreshPowerPlansAsync();
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void SetActivePlanButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || sender is not Button button || button.Tag is null)
                return;

            if (!TryGetGuidFromTag(button.Tag, out var guid))
                return;

            var loc = LocalizationService.Instance;
            var planName = (button.DataContext as PowerPlanRow)?.Name ?? guid.ToString();
            try
            {
                // Switching the power mode is easy to reverse, so the question can be switched off in Settings.
                if (AppSettingsService.Load().RequireConfirmation)
                {
                    var question = string.Format(loc["Power_Confirm_Format"], planName);
                    if (!await Dialogs.ConfirmAsync(this, loc["Power_Confirm_Title"], question, loc["Power_UseThis"], loc["Btn_Cancel"]))
                        return;
                }

                SetBusy(true);
                // No restore point here: the power mode is switched back with one click, and making a
                // restore point first would add a pointless wait of several seconds.
                PowerPlansSummaryText.Text = loc["Power_Switching"];
                var success = await Task.Run(() => _powerPlanService.SetActivePlan(guid));
                TweakLogService.Log("PowerPlan", "SetActivePlan", guid.ToString(), success, success ? null : "SetActivePlan returned false");

                await RefreshPowerPlansAsync();
                PowerPlansSummaryText.Text = success
                    ? string.Format(loc["Power_SwitchedFormat"], planName)
                    : loc["Power_SwitchFailed"];
            }
            catch (Exception ex)
            {
                PowerPlansSummaryText.Text = loc["Power_SwitchFailed"];
                TweakLogService.Log("PowerPlan", "SetActivePlan", guid.ToString(), false, ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Reads the power modes and fills the list. Never throws.</summary>
        private async Task RefreshPowerPlansAsync()
        {
            var loc = LocalizationService.Instance;
            try
            {
                var plans = await Task.Run(() => _powerPlanService.GetPowerPlans());

                if (plans == null || plans.Count == 0)
                {
                    PowerPlansSummaryText.Text = loc["Power_NoneFound"];
                    PowerPlansActivePlanText.Text = string.Empty;
                    PowerPlansActiveExplanationText.Text = string.Empty;
                    PowerPlansListView.ItemsSource = null;
                    return;
                }

                PowerPlansSummaryText.Text = string.Format(loc["Power_CountFormat"], plans.Count);

                var activePlan = plans.FirstOrDefault(p => p.IsActive);
                if (activePlan is null)
                {
                    PowerPlansActivePlanText.Text = string.Empty;
                    PowerPlansActiveExplanationText.Text = string.Empty;
                }
                else
                {
                    PowerPlansActivePlanText.Text = string.Format(loc["Power_ActiveFormat"], activePlan.Name);
                    PowerPlansActiveExplanationText.Text = GetPowerPlanExplanation(activePlan);
                }

                var rows = new List<PowerPlanRow>();
                foreach (var p in plans)
                {
                    rows.Add(new PowerPlanRow
                    {
                        Guid = p.Guid,
                        Name = p.Name,
                        Explanation = GetPowerPlanExplanation(p),
                        ButtonText = loc["Power_UseThis"],
                        ActiveText = loc["Power_InUse"],
                        CanSetActive = !p.IsActive,
                        ActiveBadgeVisibility = p.IsActive ? Visibility.Visible : Visibility.Collapsed,
                        UseButtonVisibility = p.IsActive ? Visibility.Collapsed : Visibility.Visible,
                        TechnicalInfo = string.Format(loc["Power_TechInfoFormat"], p.Guid)
                    });
                }

                PowerPlansListView.ItemsSource = rows;
            }
            catch
            {
                PowerPlansSummaryText.Text = loc["Power_LoadFailed"];
            }
        }

        private static bool TryGetGuidFromTag(object tag, out Guid guid)
        {
            if (tag is Guid g)
            {
                guid = g;
                return true;
            }

            if (Guid.TryParse(tag.ToString(), out g))
            {
                guid = g;
                return true;
            }

            guid = Guid.Empty;
            return false;
        }

        private static string GetPowerPlanExplanation(PowerPlanInfo plan)
        {
            var loc = LocalizationService.Instance;

            if (plan.Guid == BalancedPlan) return loc["Power_Explain_Balanced"];
            if (plan.Guid == HighPerformancePlan) return loc["Power_Explain_High"];
            if (plan.Guid == PowerSaverPlan) return loc["Power_Explain_Saver"];
            if (plan.Guid == UltimatePerformancePlan) return loc["Power_Explain_Ultimate"];

            // Plans added by the PC maker or by the user: guess from the (English) name when possible.
            var lower = (plan.Name ?? string.Empty).ToLowerInvariant();
            if (lower.Contains("balanced")) return loc["Power_Explain_Balanced"];
            if (lower.Contains("ultimate")) return loc["Power_Explain_Ultimate"];
            if (lower.Contains("performance")) return loc["Power_Explain_High"];
            if (lower.Contains("saver") || lower.Contains("power save") || lower.Contains("battery")) return loc["Power_Explain_Saver"];

            return loc["Power_Explain_Custom"];
        }
    }
}
