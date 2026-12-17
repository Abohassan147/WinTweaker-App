using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    /// <summary>One row of the list: a startup app described in plain words, in the app language.</summary>
    public sealed class StartupRow : INotifyPropertyChanged
    {
        private bool _isSelected;

        public StartupRow(StartupControlItem item)
        {
            Item = item;
            var loc = LocalizationService.Instance;

            Name = string.IsNullOrWhiteSpace(item.Name) ? loc["Status_Unknown"] : item.Name;

            StateText = !item.CanDisable
                ? loc["Startup_State_ViewOnly"]
                : item.IsEnabled
                    ? loc["Startup_State_On"]
                    : item.WasDisabledByWinTweaker
                        ? loc["Startup_State_OffByApp"]
                        : loc["Startup_State_Off"];

            var recommendation = item.Recommendation ?? string.Empty;
            AdviceText = recommendation.StartsWith("Keep Enabled", StringComparison.OrdinalIgnoreCase) ? loc["Startup_Advice_Keep"]
                : recommendation.StartsWith("Safe To Disable", StringComparison.OrdinalIgnoreCase) ? loc["Startup_Advice_Safe"]
                : recommendation.StartsWith("Optional", StringComparison.OrdinalIgnoreCase) ? loc["Startup_Advice_Optional"]
                : loc["Startup_Advice_Review"];

            ReasonText = loc["Startup_Reason_" + item.Category];

            PathText = item.CommandOrPath ?? string.Empty;
            HasPath = string.IsNullOrWhiteSpace(PathText) ? Visibility.Collapsed : Visibility.Visible;
            TechnicalInfo = string.Format(loc["Startup_TechInfo_Format"],
                string.IsNullOrWhiteSpace(item.Source) ? loc["Status_Unknown"] : item.Source,
                string.IsNullOrWhiteSpace(PathText) ? loc["Status_Unknown"] : PathText);
        }

        public StartupControlItem Item { get; }
        public string Name { get; }
        public string StateText { get; }
        public string AdviceText { get; }
        public string ReasonText { get; }
        public string PathText { get; }
        public Visibility HasPath { get; }
        public string TechnicalInfo { get; }
        public bool CanSelect => Item.CanDisable;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed partial class StartupControlPage : Page
    {
        private readonly StartupControlService _startupControlService = new StartupControlService();

        private readonly List<StartupControlItem> _startupItems = new();
        private List<StartupRow> _rows = new();
        private int _startupFilterIndex; // 0=All, 1=On, 2=Off by this app, 3=Can change, 4=View-only, 5=Keep, 6=Optional, 7=Safe, 8=Check first
        private bool _isPageReady;
        private bool _isBusy;

        public StartupControlPage()
        {
            InitializeComponent();
            Loaded += StartupControlPage_Loaded;
        }

        private async void StartupControlPage_Loaded(object sender, RoutedEventArgs e)
        {
            _isPageReady = true;

            if (StartupControlFilterComboBox != null && StartupControlFilterComboBox.SelectedIndex < 0)
                StartupControlFilterComboBox.SelectedIndex = 0;

            // Show the list right away; the user should not have to press Refresh first.
            await RefreshWithStatusAsync();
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
            StartupControlRefreshButton.IsEnabled = !busy;
            StartupControlDisableSelectedButton.IsEnabled = !busy;
            StartupControlRestoreSelectedButton.IsEnabled = !busy;
            StartupControlSelectRecommendedButton.IsEnabled = !busy;
            StartupControlClearSelectionButton.IsEnabled = !busy;
        }

        private async void StartupControlRefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await RefreshWithStatusAsync();
        }

        /// <summary>Reloads the list and reports the outcome in the status line. Never throws.</summary>
        private async Task RefreshWithStatusAsync()
        {
            if (_isBusy)
                return;

            var loc = LocalizationService.Instance;
            SetBusy(true);
            StartupControlLastActionText.Text = loc["Msg_StartupRefreshing"];
            try
            {
                await RefreshStartupItemsAsync();
                StartupControlLastActionText.Text = loc["Msg_StartupRefreshed"];
            }
            catch
            {
                StartupControlLastActionText.Text = loc["Msg_StartupRefreshFailed"];
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task RefreshStartupItemsAsync()
        {
            var items = await Task.Run(() => _startupControlService.ScanStartupItems());
            _startupItems.Clear();
            if (items != null)
                _startupItems.AddRange(items);

            StartupControlLastRefreshText.Text = string.Format(LocalizationService.Instance["Msg_LastRefreshFormat"], DateTimeOffset.Now.ToString("g"));
            UpdateStartupSummary();
            RefreshStartupControlView();
        }

        private void UpdateStartupSummary()
        {
            var total = _startupItems.Count;
            var enabled = _startupItems.Count(i => i.IsEnabled);
            var disabledByWt = _startupItems.Count(i => !i.IsEnabled && i.WasDisabledByWinTweaker);
            var modifiable = _startupItems.Count(i => i.CanDisable);
            var readOnly = _startupItems.Count(i => !i.CanDisable);

            StartupControlSummaryText.Text =
                string.Format(LocalizationService.Instance["Msg_StartupSummaryFormat"], total, enabled, disabledByWt, modifiable, readOnly);
        }

        private static bool HasRecommendation(StartupControlItem item, string prefix)
        {
            return (item.Recommendation ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private void RefreshStartupControlView()
        {
            IEnumerable<StartupControlItem> query = _startupItems;

            switch (_startupFilterIndex)
            {
                case 1: query = query.Where(i => i.IsEnabled); break;
                case 2: query = query.Where(i => !i.IsEnabled && i.WasDisabledByWinTweaker); break;
                case 3: query = query.Where(i => i.CanDisable); break;
                case 4: query = query.Where(i => !i.CanDisable); break;
                case 5: query = query.Where(i => HasRecommendation(i, "Keep Enabled")); break;
                case 6: query = query.Where(i => HasRecommendation(i, "Optional")); break;
                case 7: query = query.Where(i => HasRecommendation(i, "Safe To Disable")); break;
                case 8: query = query.Where(i => HasRecommendation(i, "Review Carefully")); break;
            }

            _rows = query.Select(i => new StartupRow(i)).ToList();
            StartupControlListView.ItemsSource = _rows;
            EmptyListText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void StartupControlFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isPageReady)
                return;

            var idx = StartupControlFilterComboBox.SelectedIndex;
            if (idx >= 0 && idx <= 8)
            {
                _startupFilterIndex = idx;
                RefreshStartupControlView();
            }
        }

        private void StartupControlClearSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows)
                row.IsSelected = false;

            StartupControlLastActionText.Text = LocalizationService.Instance["Msg_StartupClearedSelection"];
        }

        private void StartupControlSelectRecommendedButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _rows)
            {
                row.IsSelected = row.Item.CanDisable && row.Item.IsEnabled &&
                                 (HasRecommendation(row.Item, "Optional") || HasRecommendation(row.Item, "Safe To Disable"));
            }

            StartupControlLastActionText.Text = string.Format(
                LocalizationService.Instance["Msg_StartupSelectedRecommended"], _rows.Count(r => r.IsSelected));
        }

        private async void StartupControlDisableSelectedButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var loc = LocalizationService.Instance;
            try
            {
                var selected = _rows.Where(d => d.IsSelected).Select(d => d.Item).ToList();
                if (selected.Count == 0)
                {
                    StartupControlLastActionText.Text = loc["Msg_StartupNoItemsSelected"];
                    return;
                }

                // Turning a startup app off is easy to reverse, so the question can be switched off in Settings.
                if (AppSettingsService.Load().RequireConfirmation)
                {
                    var question = string.Format(loc["Startup_Confirm_Off_Format"], selected.Count);
                    if (!await Dialogs.ConfirmAsync(this, loc["Startup_Confirm_Off_Title"], question, loc["Btn_DisableSelected"], loc["Btn_Cancel"]))
                        return;
                }

                SetBusy(true);
                int disabled = 0, skipped = 0, failed = 0;
                foreach (var item in selected)
                {
                    if (!item.CanDisable || !item.IsEnabled)
                    {
                        skipped++;
                        continue;
                    }

                    var ok = await Task.Run(() => _startupControlService.DisableStartupItem(item, out _));
                    if (ok) disabled++; else failed++;
                }

                TweakLogService.Log("StartupControl", "Disable",
                    $"{disabled} disabled, {skipped} skipped, {failed} failed", disabled > 0 || failed == 0, failed > 0 ? "some failed" : null);

                var summary = string.Format(loc["Msg_StartupDisabledFormat"], disabled, skipped, failed);
                try
                {
                    await RefreshStartupItemsAsync();
                }
                catch
                {
                    summary += " " + loc["Msg_StartupRefreshFailedAfterDisable"];
                }
                StartupControlLastActionText.Text = summary;
            }
            catch (Exception ex)
            {
                StartupControlLastActionText.Text = string.Format(loc["Debloat_Status_ErrorFormat"], ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void StartupControlRestoreSelectedButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            var loc = LocalizationService.Instance;
            try
            {
                var selected = _rows.Where(d => d.IsSelected).Select(d => d.Item).ToList();
                if (selected.Count == 0)
                {
                    StartupControlLastActionText.Text = loc["Msg_StartupNoItemsSelected"];
                    return;
                }

                SetBusy(true);
                int restored = 0, skipped = 0, failed = 0;
                foreach (var item in selected)
                {
                    if (item.IsEnabled || !item.WasDisabledByWinTweaker)
                    {
                        skipped++;
                        continue;
                    }

                    var ok = await Task.Run(() => _startupControlService.RestoreStartupItem(item, out _));
                    if (ok) restored++; else failed++;
                }

                TweakLogService.Log("StartupControl", "Restore",
                    $"{restored} restored, {skipped} skipped, {failed} failed", restored > 0 || failed == 0, failed > 0 ? "some failed" : null);

                var summary = string.Format(loc["Msg_StartupRestoredFormat"], restored, skipped, failed);
                try
                {
                    await RefreshStartupItemsAsync();
                }
                catch
                {
                    summary += " " + loc["Msg_StartupRefreshFailedAfterRestore"];
                }
                StartupControlLastActionText.Text = summary;
            }
            catch (Exception ex)
            {
                StartupControlLastActionText.Text = string.Format(loc["Debloat_Status_ErrorFormat"], ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }
    }
}
