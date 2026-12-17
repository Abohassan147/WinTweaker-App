using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    public sealed partial class DebloatPage : Page
    {
        private enum RemovalKind
        {
            RemoveCurrentUser,
            RemoveAllUsers,
            PreventReinstall
        }

        private readonly AppxDebloatService _service = new AppxDebloatService();
        private List<AppxPackageInfo> _allPackages = new();
        private List<DebloatAppItem> _allItems = new();

        public ObservableCollection<DebloatAppItem> Apps { get; } = new ObservableCollection<DebloatAppItem>();

        public DebloatPage()
        {
            InitializeComponent();
            AppListView.ItemsSource = Apps;
            Loaded += DebloatPage_Loaded;
        }

        private async void DebloatPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_allItems.Count > 0)
                return; // already loaded (the page came back into view)
            await RefreshListAsync();
        }

        private void SetBusy(bool busy)
        {
            ProgressRing.IsActive = busy;
            RefreshButton.IsEnabled = !busy;
            RemoveCurrentUserButton.IsEnabled = !busy;
            RemoveAllUsersButton.IsEnabled = !busy;
            PreventReinstallButton.IsEnabled = !busy;
            ExportSelectionButton.IsEnabled = !busy;
            RestoreRemovedButton.IsEnabled = !busy;
            SafeDebloatButton.IsEnabled = !busy;
            GamingProfileButton.IsEnabled = !busy;
            MinimalProfileButton.IsEnabled = !busy;
            ClearSelectionButton.IsEnabled = !busy;
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await RefreshListAsync();
        }

        /// <summary>Reads the list of installed apps. Never throws: problems are shown in the status line.</summary>
        private async Task RefreshListAsync()
        {
            var loc = LocalizationService.Instance;
            SetBusy(true);
            ResultSummaryText.Text = loc["Debloat_Status_Scanning"];
            try
            {
                _allPackages = await _service.ScanPackagesAsync(null);
                _allItems = _allPackages.Select(p => new DebloatAppItem(p)).ToList();
                ApplyFilters();
                ResultSummaryText.Text = string.Format(loc["Debloat_Status_LoadedFormat"], _allPackages.Count);
            }
            catch (Exception ex)
            {
                _allPackages = new List<AppxPackageInfo>();
                _allItems = new List<DebloatAppItem>();
                Apps.Clear();
                ResultSummaryText.Text = string.Format(loc["Debloat_Status_ScanFailedFormat"], ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ApplyFilters()
        {
            var search = (SearchBox?.Text ?? "").Trim();
            var storeOnly = StoreAppsOnlyFilter?.IsChecked == true;
            var system = SystemComponentsFilter?.IsChecked == true;
            var hidden = HiddenPackagesFilter?.IsChecked == true;
            var onlySelected = ShowOnlySelectedFilter?.IsChecked == true;

            IEnumerable<DebloatAppItem> source = _allItems;

            if (onlySelected)
                source = source.Where(i => i.IsSelected);

            if (!string.IsNullOrEmpty(search))
            {
                source = source.Where(i =>
                    i.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    i.PackageFamilyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    i.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            if (storeOnly)
                source = source.Where(i => i.BackingPackage != null && !i.BackingPackage.IsSystem);
            if (system)
                source = source.Where(i => i.BackingPackage != null && i.BackingPackage.IsSystem);
            if (hidden)
                source = source.Where(i => i.BackingPackage != null && i.BackingPackage.IsHidden);

            var list = source.ToList();
            Apps.Clear();
            foreach (var item in list)
                Apps.Add(item);
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            ApplyFilters();
        }

        private void SearchBox_TextChanged(object sender, Microsoft.UI.Xaml.Controls.TextChangedEventArgs e)
        {
            ApplyFilters();
        }

        private void SafeDebloatProfile_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allItems)
                item.IsSelected = string.Equals(item.Category, "Safe to remove", StringComparison.OrdinalIgnoreCase);
            ApplyFilters();
            ShowTickedStatus("Debloat_Status_ProfileSafe");
        }

        private void GamingProfile_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allItems)
            {
                var cat = item.Category ?? "";
                var name = item.DisplayName ?? "";
                var family = item.PackageFamilyName ?? "";
                item.IsSelected = cat.Equals("Safe to remove", StringComparison.OrdinalIgnoreCase) ||
                    (cat.Equals("Optional", StringComparison.OrdinalIgnoreCase) &&
                     (name.Contains("xbox", StringComparison.OrdinalIgnoreCase) || name.Contains("teams", StringComparison.OrdinalIgnoreCase) ||
                      family.Contains("xbox", StringComparison.OrdinalIgnoreCase) || family.Contains("teams", StringComparison.OrdinalIgnoreCase)));
            }
            ApplyFilters();
            ShowTickedStatus("Debloat_Status_ProfileXboxTeams");
        }

        private void MinimalProfile_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allItems)
                item.IsSelected = !string.Equals(item.Category, "Do not remove", StringComparison.OrdinalIgnoreCase);
            ApplyFilters();
            ShowTickedStatus("Debloat_Status_ProfileAll");
        }

        private void ClearSelection_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _allItems)
                item.IsSelected = false;
            ApplyFilters();
            ResultSummaryText.Text = LocalizationService.Instance["Debloat_Status_Unticked"];
        }

        private void ShowTickedStatus(string key)
        {
            var count = _allItems.Count(i => i.IsSelected);
            ResultSummaryText.Text = string.Format(LocalizationService.Instance[key], count);
        }

        private List<AppxPackageInfo> GetSelectedPackages()
        {
            return _allItems.Where(i => i.IsSelected && i.BackingPackage != null).Select(i => i.BackingPackage!).ToList();
        }

        /// <summary>
        /// "Undo" for a removal: puts the removed apps back from the list that was saved just before removing them.
        /// </summary>
        private static void RecordDebloatUndo(string actionName, string restoreListPath)
        {
            UndoService.RecordUndo(LocalizationService.Instance["Page_Debloat_Title"], actionName, async () =>
            {
                var loc = LocalizationService.Instance;
                var service = new AppxDebloatService();
                var (restored, failed, noPath) = await service.RestoreFromJsonAsync(restoreListPath, null);
                var notRestored = failed + noPath;
                TweakLogService.Log("Debloat", "UndoRestore", $"{restored} restored, {notRestored} not restored", notRestored == 0);

                var message = string.Format(loc["Debloat_Restore_ResultFormat"], restored, notRestored);
                if (notRestored > 0)
                    message += "\n\n" + loc["Debloat_Restore_StoreHint"];
                await Dialogs.ShowMessageAsync(null, loc["Debloat_Restore_Title"], message);
            });
        }

        private async void RemoveCurrentUser_Click(object sender, RoutedEventArgs e)
        {
            await RunRemovalAsync(RemovalKind.RemoveCurrentUser);
        }

        private async void RemoveAllUsers_Click(object sender, RoutedEventArgs e)
        {
            await RunRemovalAsync(RemovalKind.RemoveAllUsers);
        }

        private async void PreventReinstall_Click(object sender, RoutedEventArgs e)
        {
            await RunRemovalAsync(RemovalKind.PreventReinstall);
        }

        /// <summary>One flow for the three "remove" buttons: check, ask, safety backup, remove, report. Never throws.</summary>
        private async Task RunRemovalAsync(RemovalKind kind)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var allowed = GetSelectedPackages().Where(p => !_service.IsNeverRemove(p)).ToList();
                if (allowed.Count == 0)
                {
                    await Dialogs.ShowMessageAsync(this, loc["Debloat_NothingTicked_Title"], loc["Debloat_NothingTicked"]);
                    return;
                }

                // Changing things for every account on the PC needs administrator rights.
                if (kind != RemovalKind.RemoveCurrentUser && !AdminHelper.IsAdmin)
                {
                    if (await Dialogs.ConfirmAsync(this, loc["Msg_NeedsAdmin_Title"], loc["Msg_NeedsAdmin_Restart"], loc["Btn_RestartAsAdmin"], loc["Btn_Cancel"]))
                        AdminHelper.RestartAsAdmin();
                    return;
                }

                var (titleKey, messageKey, actionKey, busyKey) = kind switch
                {
                    RemovalKind.RemoveAllUsers => ("Debloat_Confirm_AllUsers_Title", "Debloat_Confirm_AllUsers_Format", "Debloat_Confirm_RemoveButton", "Debloat_Status_Removing"),
                    RemovalKind.PreventReinstall => ("Debloat_Confirm_Prevent_Title", "Debloat_Confirm_Prevent_Format", "Debloat_Confirm_PreventButton", "Debloat_Status_Preventing"),
                    _ => ("Debloat_Confirm_CurrentUser_Title", "Debloat_Confirm_CurrentUser_Format", "Debloat_Confirm_RemoveButton", "Debloat_Status_Removing")
                };

                const int maxNamesShown = 12;
                var names = string.Join("\n", allowed.Take(maxNamesShown).Select(p => "• " + AppNames.Friendly(p.Name)));
                if (allowed.Count > maxNamesShown)
                    names += "\n…";
                var message = string.Format(loc[messageKey], allowed.Count) + "\n\n" + names;

                if (!await PageActions.ConfirmDestructiveAsync(this, loc[titleKey], message, loc[actionKey]))
                    return;

                SetBusy(true);
                ResultSummaryText.Text = loc["Debloat_Status_SafetyBackup"];
                if (!await PageActions.EnsureRestorePointAsync(this, "Debloat " + kind))
                {
                    ResultSummaryText.Text = loc["Msg_NoChangesApplied"];
                    return;
                }

                // Save a list of what is about to be removed, so it can be brought back later.
                string? restoreListPath = null;
                try
                {
                    restoreListPath = Path.Combine(TweakBackupService.GetBackupFolder(), $"RemovedApps_{DateTime.Now:yyyyMMdd_HHmmss}.json");
                    await _service.ExportToJsonAsync(allowed, restoreListPath);
                }
                catch
                {
                    restoreListPath = null;
                }

                ResultSummaryText.Text = loc[busyKey];
                var (removed, failed) = kind switch
                {
                    RemovalKind.RemoveAllUsers => await _service.RemoveForAllUsersAsync(allowed, null),
                    RemovalKind.PreventReinstall => await _service.PreventReinstallAsync(allowed, null),
                    _ => await _service.RemoveForCurrentUserAsync(allowed, null)
                };

                TweakLogService.Log("Debloat", kind.ToString(), $"{removed} done, {failed} failed", failed == 0);

                if (removed > 0 && restoreListPath != null && kind != RemovalKind.PreventReinstall)
                    RecordDebloatUndo(loc["Debloat_Undo_ActionName"], restoreListPath);

                if (kind != RemovalKind.PreventReinstall)
                    await RefreshListAsync();

                var summary = string.Format(loc[kind == RemovalKind.PreventReinstall ? "Debloat_Status_PreventDoneFormat" : "Debloat_Status_DoneFormat"], removed, failed);
                if (failed > 0)
                    summary += " " + loc["Debloat_Status_FailedHint"];
                ResultSummaryText.Text = summary;
            }
            catch (Exception ex)
            {
                ResultSummaryText.Text = string.Format(loc["Debloat_Status_ErrorFormat"], ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void ExportSelection_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var selected = GetSelectedPackages();
                if (selected.Count == 0)
                {
                    await Dialogs.ShowMessageAsync(this, loc["Debloat_NothingTicked_Title"], loc["Debloat_Export_NothingTicked"]);
                    return;
                }

                // The Windows App SDK picker also works when the app runs as administrator.
                var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(App.MainWindowInstance!.AppWindow.Id)
                {
                    SuggestedFileName = "WinTweaker_apps_list",
                    DefaultFileExtension = ".json",
                    SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary
                };
                picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
                var file = await picker.PickSaveFileAsync();
                if (file == null || string.IsNullOrEmpty(file.Path))
                    return;

                SetBusy(true);
                await _service.ExportToJsonAsync(selected, file.Path);
                TweakLogService.Log("Debloat", "Export", file.Path, true);
                ResultSummaryText.Text = string.Format(loc["Debloat_Status_ExportedFormat"], selected.Count, file.Path);
            }
            catch (Exception ex)
            {
                ResultSummaryText.Text = string.Format(loc["Debloat_Status_ErrorFormat"], ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void OpenProfessionalTools_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Frame?.Navigate(typeof(ToolsHubPage));
            }
            catch
            {
            }
        }

        private async void RestoreRemoved_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                // The app saves a list every time it removes something, so a beginner never has to look for a file.
                // Apps that are still installed are skipped, so going through every saved list is safe.
                var lists = new List<string>();
                try
                {
                    lists.AddRange(Directory.GetFiles(TweakBackupService.GetBackupFolder(), "RemovedApps_*.json"));
                }
                catch
                {
                    // No backup folder yet: nothing was removed with this app.
                }

                if (lists.Count == 0)
                {
                    // Nothing saved by the app: let the user choose a list they saved themselves.
                    var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(App.MainWindowInstance!.AppWindow.Id)
                    {
                        SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary
                    };
                    picker.FileTypeFilter.Add(".json");
                    var file = await picker.PickSingleFileAsync();
                    if (file == null || string.IsNullOrEmpty(file.Path))
                        return;
                    lists.Add(file.Path);
                }

                SetBusy(true);
                ResultSummaryText.Text = loc["Debloat_Status_Restoring"];
                int restored = 0, notRestored = 0;
                foreach (var list in lists)
                {
                    var (ok, failed, noPath) = await _service.RestoreFromJsonAsync(list, null);
                    restored += ok;
                    notRestored += failed + noPath;
                }
                TweakLogService.Log("Debloat", "Restore", $"{restored} restored, {notRestored} not restored", notRestored == 0);

                await RefreshListAsync();
                var summary = string.Format(loc["Debloat_Restore_ResultFormat"], restored, notRestored);
                if (notRestored > 0)
                    summary += " " + loc["Debloat_Restore_StoreHint"];
                ResultSummaryText.Text = summary;
            }
            catch (Exception ex)
            {
                ResultSummaryText.Text = string.Format(loc["Debloat_Status_ErrorFormat"], ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }
    }

    /// <summary>
    /// UI model for one app/package row. BackingPackage links to the underlying AppxPackageInfo for actions.
    /// </summary>
    public class DebloatAppItem : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isSelected;

        public string DisplayName { get; set; } = string.Empty;
        public string PackageFamilyName { get; set; } = string.Empty;
        public string PackageFullName { get; set; } = string.Empty;
        public string Publisher { get; set; } = string.Empty;
        public string InstalledSizeDisplay { get; set; } = string.Empty;

        /// <summary>Service value, used by the logic: "Safe to remove", "Optional" or "Do not remove".</summary>
        public string Category { get; set; } = "Optional";

        /// <summary>The advice shown to the user, in the app language.</summary>
        public string CategoryDisplay { get; set; } = string.Empty;

        public Brush CategoryBadgeBrush { get; set; } = new SolidColorBrush(Colors.Gray);
        public AppxPackageInfo? BackingPackage { get; set; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public DebloatAppItem() { }

        public DebloatAppItem(AppxPackageInfo p)
        {
            BackingPackage = p;
            DisplayName = AppNames.Friendly(p.Name);
            PackageFamilyName = p.PackageFamilyName ?? string.Empty;
            PackageFullName = p.PackageFullName ?? string.Empty;
            Publisher = p.Publisher ?? string.Empty;
            InstalledSizeDisplay = p.SizeMb > 0 ? $"{p.SizeMb:F1} MB" : "—";
            ApplyCategory(p.Category);
        }

        public DebloatAppItem(string packageFamilyName, string category, double sizeMb, bool isSelected)
        {
            PackageFamilyName = packageFamilyName;
            DisplayName = packageFamilyName;
            PackageFullName = packageFamilyName;
            Publisher = "Microsoft Corporation";
            InstalledSizeDisplay = sizeMb > 0 ? $"{sizeMb:F1} MB" : "—";
            IsSelected = isSelected;
            ApplyCategory(category);
        }

        private void ApplyCategory(string? category)
        {
            var loc = LocalizationService.Instance;
            Category = category ?? "Optional";
            switch (Category)
            {
                case "Safe to remove":
                    CategoryDisplay = loc["Debloat_Category_Safe"];
                    CategoryBadgeBrush = new SolidColorBrush(Colors.DarkGreen);
                    break;
                case "Do not remove":
                    CategoryDisplay = loc["Debloat_Category_Keep"];
                    CategoryBadgeBrush = new SolidColorBrush(Colors.DarkRed);
                    break;
                case "Optional":
                    CategoryDisplay = loc["Debloat_Category_Optional"];
                    CategoryBadgeBrush = new SolidColorBrush(Colors.DarkOrange);
                    break;
                default:
                    CategoryDisplay = Category;
                    CategoryBadgeBrush = new SolidColorBrush(Colors.Gray);
                    break;
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
}
