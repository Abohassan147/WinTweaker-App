using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    /// <summary>Display item for temp folder picker (title + path).</summary>
    public sealed class TempFolderItem
    {
        public string Title { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
    }

    public sealed partial class TempCleanupPage : Page
    {
        private readonly TempCleanupService _tempCleanupService = new TempCleanupService();
        private TempCleanupResult? _lastScanResult;

        public TempCleanupPage()
        {
            InitializeComponent();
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
            BusyRing.IsActive = busy;
            ScanButton.IsEnabled = !busy;
            if (busy)
                CleanButton.IsEnabled = false;
        }

        private async void ScanButton_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            SetBusy(true);
            ScanSummaryText.Text = loc["Msg_ScanningTemp"];

            try
            {
                _lastScanResult = await Task.Run(() => _tempCleanupService.ScanUserTemp());
                if (_lastScanResult is null)
                {
                    ScanSummaryText.Text = loc["Msg_ScanFailed"];
                    LastScanText.Text = loc["Msg_LastScanError"];
                    return;
                }

                UpdateScanSummary(_lastScanResult);
            }
            catch
            {
                _lastScanResult = null;
                ScanSummaryText.Text = loc["Msg_ScanFailed"];
                LastScanText.Text = loc["Msg_LastScanError"];
            }
            finally
            {
                SetBusy(false);
                CleanButton.IsEnabled = _lastScanResult is { FileCount: > 0 };
            }
        }

        private async void CleanButton_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var scan = _lastScanResult;
                if (scan is null || scan.FileCount == 0)
                {
                    LastCleanText.Text = loc["Msg_LastCleanNothing"];
                    LastCleanDetailsText.Text = string.Empty;
                    return;
                }

                // Ask first: deleted files do not go to the Recycle Bin.
                var question = string.Format(loc["TempClean_Confirm_Format"], scan.FileCount, PageActions.FormatBytes(scan.TotalSizeBytes));
                if (!await PageActions.ConfirmDestructiveAsync(this, loc["TempClean_Confirm_Title"], question, loc["TempClean_Confirm_Button"]))
                    return;

                SetBusy(true);
                LastCleanText.Text = loc["Debloat_Status_SafetyBackup"];
                LastCleanDetailsText.Text = string.Empty;
                if (!await PageActions.EnsureRestorePointAsync(this, "TempCleanup Clean"))
                {
                    LastCleanText.Text = loc["Msg_NoChangesApplied"];
                    return;
                }

                LastCleanText.Text = loc["Msg_LastCleanRunning"];
                var cleanResult = await Task.Run(() => _tempCleanupService.CleanUserTemp(scan));
                if (cleanResult is null)
                {
                    LastCleanText.Text = loc["Msg_LastCleanError"];
                    LastCleanDetailsText.Text = loc["Msg_CleanDetailsFailed"];
                    TweakLogService.Log("TempCleanup", "Clean", "Clean failed or no result", false);
                }
                else
                {
                    UpdateCleanSummary(cleanResult);
                    TweakLogService.Log("TempCleanup", "Clean",
                        $"{cleanResult.DeletedFileCount} files, {PageActions.FormatBytes(cleanResult.FreedSizeBytes)} freed", true);
                }

                // Check again so the numbers show what is left.
                _lastScanResult = await Task.Run(() => _tempCleanupService.ScanUserTemp());
                if (_lastScanResult is not null)
                    UpdateScanSummary(_lastScanResult);
            }
            catch (Exception ex)
            {
                LastCleanText.Text = loc["Msg_LastCleanError"];
                LastCleanDetailsText.Text = loc["Msg_CleanDetailsFailed"];
                TweakLogService.Log("TempCleanup", "Clean", ex.Message, false, ex.Message);
            }
            finally
            {
                SetBusy(false);
                CleanButton.IsEnabled = _lastScanResult is { FileCount: > 0 };
            }
        }

        private void UpdateScanSummary(TempCleanupResult result)
        {
            var loc = LocalizationService.Instance;
            ScanSummaryText.Text = result.FileCount == 0
                ? loc["TempClean_NothingFound"]
                : string.Format(loc["Msg_FilesFoldersSizeFormat"], result.FileCount, result.DirectoryCount, PageActions.FormatBytes(result.TotalSizeBytes));
            LastScanText.Text = string.Format(loc["Msg_LastScanFormat"], result.ScanTime.ToLocalTime().ToString("g"));
        }

        private void UpdateCleanSummary(TempCleanupResult result)
        {
            var loc = LocalizationService.Instance;
            LastCleanText.Text = string.Format(loc["Msg_LastCleanCompletedFormat"], DateTimeOffset.Now.ToString("g"));
            LastCleanDetailsText.Text = string.Format(loc["Msg_CleanDetailsFormat"],
                result.DeletedFileCount, result.SkippedFileCount, PageActions.FormatBytes(result.FreedSizeBytes));
        }

        private async void OpenTempFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var loc = LocalizationService.Instance;
                var folders = GetAvailableTempFolders(loc);
                if (folders.Count == 0)
                {
                    await Dialogs.ShowMessageAsync(this, loc["Dialog_OpenTempFolder_Title"], loc["Msg_NoTempFoldersFound"]);
                    return;
                }

                if (folders.Count == 1)
                {
                    await OpenFolderInExplorerAsync(folders[0].Path);
                    return;
                }

                var dialog = new ContentDialog
                {
                    Title = loc["Dialog_OpenTempFolder_Title"],
                    CloseButtonText = loc["Btn_Cancel"],
                    DefaultButton = ContentDialogButton.Close
                };

                string? chosenPath = null;
                var panel = new StackPanel { Spacing = 8 };
                foreach (var item in folders)
                {
                    var content = new StackPanel { Spacing = 2 };
                    content.Children.Add(new TextBlock
                    {
                        Text = item.Title,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.WrapWholeWords
                    });
                    content.Children.Add(new TextBlock
                    {
                        Text = item.Path,
                        FontSize = 12,
                        Opacity = 0.8,
                        TextWrapping = TextWrapping.Wrap,
                        FlowDirection = FlowDirection.LeftToRight
                    });

                    var pathToOpen = item.Path;
                    var button = new Button
                    {
                        Content = content,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(12, 8, 12, 8)
                    };
                    button.Click += (_, _) =>
                    {
                        chosenPath = pathToOpen;
                        dialog.Hide();
                    };
                    panel.Children.Add(button);
                }

                dialog.Content = new ScrollViewer
                {
                    Content = panel,
                    MaxHeight = 360,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                };

                await Dialogs.ShowAsync(this, dialog);
                if (chosenPath != null)
                    await OpenFolderInExplorerAsync(chosenPath);
            }
            catch
            {
                // Opening a folder is optional; never crash because of it.
            }
        }

        private static List<TempFolderItem> GetAvailableTempFolders(LocalizationService loc)
        {
            var list = new List<TempFolderItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddIfExists(string fullPath, string titleKey)
            {
                if (string.IsNullOrWhiteSpace(fullPath))
                    return;
                try
                {
                    var normalized = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (!Directory.Exists(normalized) || !seen.Add(normalized))
                        return;
                    list.Add(new TempFolderItem { Title = loc[titleKey], Path = normalized });
                }
                catch
                {
                    // Skip folders that cannot be read.
                }
            }

            AddIfExists(Path.GetTempPath(), "TempFolder_UserTemp_Title");

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
                AddIfExists(Path.Combine(localAppData, "Temp"), "TempFolder_LocalAppTemp_Title");

            var systemTemp = Environment.GetEnvironmentVariable("TEMP", EnvironmentVariableTarget.Machine);
            if (string.IsNullOrEmpty(systemTemp))
                systemTemp = "%SystemRoot%\\Temp";
            AddIfExists(Environment.ExpandEnvironmentVariables(systemTemp), "TempFolder_SystemTemp_Title");

            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(windows))
                AddIfExists(Path.Combine(windows, "Prefetch"), "TempFolder_Prefetch_Title");

            if (!string.IsNullOrEmpty(localAppData))
                AddIfExists(Path.Combine(localAppData, "Microsoft", "Windows", "INetCache"), "TempFolder_INetCache_Title");

            return list;
        }

        private async Task OpenFolderInExplorerAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return;
            if (!PageActions.OpenFolder(path, out var error))
            {
                var loc = LocalizationService.Instance;
                await Dialogs.ShowMessageAsync(this, loc["Msg_OpenFolderFailed"],
                    string.Format(loc["Msg_OpenFolderFailed_Detail"], path, error ?? string.Empty));
            }
        }
    }
}
