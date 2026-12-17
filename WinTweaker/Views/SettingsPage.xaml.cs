using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using WinTweaker.Helpers;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    public sealed partial class SettingsPage : Page
    {
        private bool _isInitialized;

        public SettingsPage()
        {
            InitializeComponent();
            Loaded += SettingsPage_Loaded;
        }

        private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
        {
            _isInitialized = false;
            LoadPreferences();
            _isInitialized = true;
        }

        private void LoadPreferences()
        {
            var settings = AppSettingsService.Load();

            // Theme
            switch (settings.Theme ?? "Default")
            {
                case "Light": ThemeComboBox.SelectedIndex = 1; break;
                case "Dark": ThemeComboBox.SelectedIndex = 2; break;
                default: ThemeComboBox.SelectedIndex = 0; break;
            }

            // Language
            var lang = settings.Language ?? "en-US";
            LanguageComboBox.SelectedIndex = lang == "ar" ? 1 : lang == "he" ? 2 : 0;

            // Font size
            var fontSize = settings.FontSize ?? "Normal";
            FontSizeComboBox.SelectedIndex = fontSize == "Small" ? 0 : fontSize == "Large" ? 2 : 1;

            // Behavior
            RememberLastPageCheckBox.IsChecked = settings.RememberLastPage;
            RequireConfirmationCheckBox.IsChecked = settings.RequireConfirmation;
            ShowSuccessToastsCheckBox.IsChecked = settings.ShowSuccessToasts;
            AutoReturnAfterToolExitCheckBox.IsChecked = settings.AutoReturnAfterToolExit;

            // Activity record
            EnableActivityLogCheckBox.IsChecked = settings.EnableActivityLog;
            if (settings.LogRetentionDays == 0)
                LogRetentionComboBox.SelectedIndex = 2;
            else if (settings.LogRetentionDays <= 7)
                LogRetentionComboBox.SelectedIndex = 0;
            else
                LogRetentionComboBox.SelectedIndex = 1;

            // About
            AppVersionText.Text = string.Format(LocalizationService.Instance["Settings_AppVersion_Format"], App.VersionString);
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || LanguageComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string lang)
                return;

            var settings = AppSettingsService.Load();
            if (string.Equals(settings.Language, lang, StringComparison.Ordinal))
                return;

            settings.Language = lang;
            SaveSettings(settings);
            LocalizationService.Instance.SetCultureFromLanguageTag(lang);
            App.ApplyFlowDirection();
            ReloadPage();
        }

        /// <summary>Opens a fresh copy of this page so every text uses the new language, without growing the Back history.</summary>
        private void ReloadPage()
        {
            _isInitialized = false;
            var frame = Frame;
            if (frame == null)
                return;
            try
            {
                if (frame.Navigate(typeof(SettingsPage), null, new SuppressNavigationTransitionInfo()) && frame.BackStack.Count > 0)
                    frame.BackStack.RemoveAt(frame.BackStack.Count - 1);
            }
            catch
            {
                _isInitialized = true;
            }
        }

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized) return;
            if (ThemeComboBox.SelectedItem is ComboBoxItem item && item.Tag is string themeValue)
            {
                // settings.json is the only place the theme is stored (the app is not packaged,
                // so ApplicationData.Current must not be used here).
                var appSettings = AppSettingsService.Load();
                appSettings.Theme = themeValue;
                SaveSettings(appSettings);
                ApplyTheme(themeValue);
            }
        }

        private void FontSizeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || FontSizeComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string size)
                return;
            var settings = AppSettingsService.Load();
            settings.FontSize = size;
            SaveSettings(settings);
            ApplyFontSize(size);
        }

        private void BehaviorCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized) return;
            var settings = AppSettingsService.Load();
            settings.RememberLastPage = RememberLastPageCheckBox.IsChecked == true;
            settings.RequireConfirmation = RequireConfirmationCheckBox.IsChecked == true;
            settings.ShowSuccessToasts = ShowSuccessToastsCheckBox.IsChecked == true;
            settings.AutoReturnAfterToolExit = AutoReturnAfterToolExitCheckBox.IsChecked == true;
            settings.EnableActivityLog = EnableActivityLogCheckBox.IsChecked == true;
            SaveSettings(settings);
        }

        private void LogRetentionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isInitialized || LogRetentionComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
                return;
            var settings = AppSettingsService.Load();
            settings.LogRetentionDays = int.TryParse(tag, out var days) ? days : 30;
            SaveSettings(settings);
            try { TweakLogService.ApplyRetention(); } catch { }
        }

        private async void CreateRestorePointNow_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            var button = sender as Button;
            if (button != null)
                button.IsEnabled = false;
            RestorePointRing.IsActive = true;
            try
            {
                var (success, errorMessage) = await Task.Run(() => RestorePointGateService.RequireRestorePointBeforeTweak("Manual", force: true));
                if (success)
                    await Dialogs.ShowMessageAsync(this, loc["Msg_RestorePointCreated"], loc["Msg_RestorePointCreated_Detail"]);
                else
                    await Dialogs.ShowMessageAsync(this, loc["Msg_RestorePointFailed_Title"],
                        string.IsNullOrWhiteSpace(errorMessage) ? loc["Msg_RestorePointFailed"] : errorMessage + "\n\n" + loc["Msg_RestorePointFailed"]);
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Msg_RestorePointFailed_Title"], ex.Message);
            }
            finally
            {
                RestorePointRing.IsActive = false;
                if (button != null)
                    button.IsEnabled = true;
            }
        }

        private async void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var path = TweakLogService.GetLogFolder();
                if (!PageActions.OpenFolder(path, out var error))
                {
                    var loc = LocalizationService.Instance;
                    await Dialogs.ShowMessageAsync(this, loc["Msg_OpenFolderFailed"],
                        string.Format(loc["Msg_OpenFolderFailed_Detail"], path, error ?? string.Empty));
                }
            }
            catch
            {
                // Nothing else to do: the folder simply did not open.
            }
        }

        private async void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            var button = sender as Button;
            if (button != null)
                button.IsEnabled = false;
            CopyDiagnosticsStatus.Text = loc["Status_Loading"];
            try
            {
                // Reading hardware details can take a few seconds; the service does it off the UI thread.
                var profile = await SystemDetectionService.GetMachineProfileAsync();
                var copied = PageActions.CopyText(PageActions.BuildPcSummary(profile));
                CopyDiagnosticsStatus.Text = copied ? loc["Msg_CopiedToClipboard"] : loc["Msg_CopyFailed"];
            }
            catch
            {
                CopyDiagnosticsStatus.Text = loc["Msg_CopyFailed"];
            }
            finally
            {
                if (button != null)
                    button.IsEnabled = true;
            }
        }

        /// <summary>Saves the settings and lets the activity record pick up the change right away.</summary>
        private static void SaveSettings(AppSettings settings)
        {
            AppSettingsService.Save(settings);
            TweakLogService.InvalidateSettingsCache();
        }

        private static void ApplyTheme(string themeValue)
        {
            var theme = themeValue switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
            if (App.MainWindowInstance?.Content is FrameworkElement root)
                root.RequestedTheme = theme;
        }

        private static void ApplyFontSize(string size)
        {
            try
            {
                if (App.MainWindowInstance is MainWindow mainWindow)
                    mainWindow.ApplyFontSize(size);
            }
            catch { }
        }
    }
}
