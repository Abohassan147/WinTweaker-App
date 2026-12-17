using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.Windows.Storage.Pickers;
using WinTweaker.Helpers;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    public sealed partial class AdvancedPage : Page
    {
        public AdvancedPage()
        {
            InitializeComponent();
            Loaded += AdvancedPage_Loaded;
        }

        private void AdvancedPage_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateUndoButtonState();
        }

        private void UpdateUndoButtonState()
        {
            var loc = LocalizationService.Instance;
            var info = UndoService.GetLastUndoInfo();
            if (info.HasValue)
            {
                UndoLastButton.IsEnabled = true;
                UndoLastInfoText.Text = string.Format(loc["Msg_LastUndoInfo_Format"], info.Value.Source, info.Value.ActionName);
            }
            else
            {
                UndoLastButton.IsEnabled = false;
                UndoLastInfoText.Text = loc["Msg_NoUndoAvailable"];
            }
        }

        private async void UndoLast_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            UndoLastButton.IsEnabled = false;
            UndoLastInfoText.Text = loc["Msg_Undoing"];
            string result;
            try
            {
                var done = await UndoService.UndoLastAsync();
                if (done)
                {
                    result = loc["Msg_UndoCompleted"];
                    TweakLogService.Log("Advanced", "UndoLast", "Reverted last change", true);
                }
                else
                {
                    result = loc["Msg_UndoNothing"];
                }
            }
            catch
            {
                result = loc["Msg_UndoFailed"];
            }

            UpdateUndoButtonState();
            UndoResultText.Text = result;
        }

        private async void ViewChangeHistory_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var loc = LocalizationService.Instance;
                var lines = await Task.Run(() => TweakLogService.GetLastLogLines(20));
                var text = lines.Count == 0
                    ? loc["Msg_NoChangeHistory"]
                    : string.Join(Environment.NewLine, lines);
                var dialog = new ContentDialog
                {
                    Title = loc["Card_ChangeHistory"],
                    Content = new ScrollViewer
                    {
                        MaxHeight = 360,
                        Content = new TextBlock
                        {
                            Text = text,
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                            FontSize = 12,
                            // Record lines are written in English, so keep them left-to-right.
                            FlowDirection = lines.Count == 0 ? loc.FlowDirection : FlowDirection.LeftToRight
                        }
                    },
                    CloseButtonText = loc["Btn_Close"],
                    DefaultButton = ContentDialogButton.Close
                };
                await Dialogs.ShowAsync(this, dialog);
            }
            catch
            {
                // Showing the history is optional; never crash because of it.
            }
        }

        private async void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var path = TweakBackupService.GetBackupFolder();
                if (!PageActions.OpenFolder(path, out var error))
                {
                    var loc = LocalizationService.Instance;
                    await Dialogs.ShowMessageAsync(this, loc["Msg_OpenFolderFailed"],
                        string.Format(loc["Msg_OpenFolderFailed_Detail"], path, error ?? string.Empty));
                }
            }
            catch
            {
            }
        }

        private async void ExportSettings_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var picker = new FileSavePicker(App.MainWindowInstance!.AppWindow.Id)
                {
                    SuggestedFileName = "WinTweaker_Settings",
                    DefaultFileExtension = ".json"
                };
                picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
                var file = await picker.PickSaveFileAsync();
                if (file == null || string.IsNullOrEmpty(file.Path))
                    return;

                var settings = AppSettingsService.Load();
                var json = JsonSerializer.Serialize(settings, WinTweakerJsonContext.Default.AppSettings);
                await File.WriteAllTextAsync(file.Path, json);
                await Dialogs.ShowMessageAsync(this, loc["Msg_ExportSettings_Title"], string.Format(loc["Msg_ExportSettings_DoneFormat"], file.Path));
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Msg_ExportSettings_Failed"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        private async void ImportSettings_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var picker = new FileOpenPicker(App.MainWindowInstance!.AppWindow.Id);
                picker.FileTypeFilter.Add(".json");
                var file = await picker.PickSingleFileAsync();
                if (file == null || string.IsNullOrEmpty(file.Path))
                    return;

                var json = await File.ReadAllTextAsync(file.Path);
                AppSettings? settings;
                try
                {
                    settings = JsonSerializer.Deserialize(json, WinTweakerJsonContext.Default.AppSettings);
                }
                catch (JsonException)
                {
                    settings = null;
                }

                if (settings == null)
                {
                    await Dialogs.ShowMessageAsync(this, loc["Msg_ImportSettings_Failed"], loc["Msg_ImportSettings_NotValid"]);
                    return;
                }

                // A hand-edited file may leave these empty; fall back to safe values.
                settings.Theme = string.IsNullOrWhiteSpace(settings.Theme) ? "Default" : settings.Theme;
                settings.Language = string.IsNullOrWhiteSpace(settings.Language) ? "en-US" : settings.Language;
                settings.FontSize = string.IsNullOrWhiteSpace(settings.FontSize) ? "Normal" : settings.FontSize;
                settings.CustomToolPaths ??= new Dictionary<string, string>();

                AppSettingsService.Save(settings);
                TweakLogService.InvalidateSettingsCache();
                ApplySettingsToApp(settings);

                // Read the texts again: the language may just have changed.
                loc = LocalizationService.Instance;
                await Dialogs.ShowMessageAsync(this, loc["Msg_ImportSettings_Title"], loc["Msg_ImportSettings_Content"]);
                ReloadPage();
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Msg_ImportSettings_Failed"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        /// <summary>Makes the running app follow the given settings: colours, language, direction and text size.</summary>
        private static void ApplySettingsToApp(AppSettings settings)
        {
            App.ApplySavedTheme(settings.Theme);
            LocalizationService.Instance.SetCultureFromLanguageTag(settings.Language ?? "en-US");
            App.ApplyFlowDirection();
            (App.MainWindowInstance as MainWindow)?.ApplyFontSize(settings.FontSize ?? "Normal");
        }

        /// <summary>Opens a fresh copy of this page so texts set from code use the current language.</summary>
        private void ReloadPage()
        {
            var frame = Frame;
            if (frame == null)
                return;
            try
            {
                if (frame.Navigate(typeof(AdvancedPage), null, new SuppressNavigationTransitionInfo()) && frame.BackStack.Count > 0)
                    frame.BackStack.RemoveAt(frame.BackStack.Count - 1);
            }
            catch
            {
            }
        }

        private void OpenEventViewer_Click(object sender, RoutedEventArgs e) => StartWindowsTool("eventvwr.msc", null);

        private void OpenReliabilityMonitor_Click(object sender, RoutedEventArgs e) => StartWindowsTool("perfmon", "/rel");

        private void OpenSystemInfo_Click(object sender, RoutedEventArgs e) => StartWindowsTool("msinfo32.exe", null);

        private async void StartWindowsTool(string fileName, string? arguments)
        {
            try
            {
                var info = new ProcessStartInfo { FileName = fileName, UseShellExecute = true };
                if (!string.IsNullOrEmpty(arguments))
                    info.Arguments = arguments;
                Process.Start(info);
            }
            catch (Exception ex)
            {
                var loc = LocalizationService.Instance;
                await Dialogs.ShowMessageAsync(this, loc["Msg_WindowsToolFailed"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        private async void CopyDiagnosticReport_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            var button = sender as Button;
            if (button != null)
                button.IsEnabled = false;
            CopyReportStatus.Text = loc["Status_Loading"];
            try
            {
                // Reading hardware details can take a few seconds; the service does it off the UI thread.
                var profile = await SystemDetectionService.GetMachineProfileAsync();
                var copied = PageActions.CopyText(PageActions.BuildPcSummary(profile));
                CopyReportStatus.Text = copied ? loc["Msg_CopiedToClipboard"] : loc["Msg_CopyFailed"];
            }
            catch
            {
                CopyReportStatus.Text = loc["Msg_CopyFailed"];
            }
            finally
            {
                if (button != null)
                    button.IsEnabled = true;
            }
        }

        private async void ClearAppCache_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                if (!await PageActions.ConfirmDestructiveAsync(this, loc["Msg_ClearCache_Title"], loc["Msg_ClearCache_Content"], loc["Btn_Clear"]))
                    return;

                var folder = TweakLogService.GetLogFolder();
                var deleted = await Task.Run(() =>
                {
                    var count = 0;
                    if (!Directory.Exists(folder))
                        return count;
                    foreach (var file in Directory.GetFiles(folder))
                    {
                        try
                        {
                            File.Delete(file);
                            count++;
                        }
                        catch
                        {
                            // A file in use is simply left alone.
                        }
                    }
                    return count;
                });

                await Dialogs.ShowMessageAsync(this, loc["Msg_ClearCache_Title"], string.Format(loc["Msg_ClearCache_DoneFormat"], deleted));
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Title_SomethingWentWrong"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        private async void ResetToDefaults_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            try
            {
                if (!await PageActions.ConfirmDestructiveAsync(this, loc["Msg_ResetDefaults_Title"], loc["Msg_ResetDefaults_Content"], loc["Btn_Reset"]))
                    return;

                var defaults = new AppSettings();
                AppSettingsService.Save(defaults);
                TweakLogService.InvalidateSettingsCache();
                ApplySettingsToApp(defaults);

                loc = LocalizationService.Instance;
                await Dialogs.ShowMessageAsync(this, loc["Msg_ResetDefaults_Title"], loc["Msg_ResetDefaults_Done"]);
                ReloadPage();
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Title_SomethingWentWrong"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }
    }
}
