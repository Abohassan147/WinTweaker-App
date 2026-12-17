using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using WinTweaker.Controls;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    public sealed partial class ToolsHubPage : Page
    {
        private readonly ToolManagerService _service = ToolManagerService.Instance;
        private IReadOnlyList<ToolDefinition> _tools = Array.Empty<ToolDefinition>();
        private readonly Dictionary<string, (TextBlock StatusText, TextBlock VersionText, Button InstallBtn, Button OpenBtn, Button UpdateBtn, Button SelectLaunchBtn)> _cardControls = new();
        private bool _isLoadingStates;

        public ToolsHubPage()
        {
            InitializeComponent();
            Loaded += ToolsHubPage_Loaded;
            Unloaded += ToolsHubPage_Unloaded;
        }

        private async void ToolsHubPage_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                BuildToolCards();
                _service.ToolStateChanged -= OnToolStateChanged;
                _service.ToolStateChanged += OnToolStateChanged;
            }
            catch
            {
                // The cards could not be built; the page stays empty instead of crashing.
                return;
            }

            // One detection pass per page load is enough.
            await LoadToolStatesAsync();
        }

        private void ToolsHubPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _service.ToolStateChanged -= OnToolStateChanged;
        }

        private void OnToolStateChanged(object? sender, ToolStateChangedEventArgs e)
        {
            DispatcherQueue.TryEnqueue(() => UpdateCard(e.Tool, e.IsInstalled, e.LaunchPath));
        }

        /// <summary>Checks one tool (installed? where? which version?) and updates its card. Never throws.</summary>
        private async Task RefreshToolCardAsync(ToolDefinition tool)
        {
            try
            {
                // The detection may start winget and read the registry, so keep it off the UI thread.
                var (isInstalled, path, version) = await Task.Run(async () =>
                {
                    var (installed, launchPath) = await _service.DetectInstalledAsync(tool).ConfigureAwait(false);
                    var installedPath = _service.GetInstalledPath(tool);
                    var installedVersion = installed
                        ? await ToolManagerService.GetInstalledVersionAsync(tool).ConfigureAwait(false)
                        : null;
                    return (installed, installedPath ?? launchPath, installedVersion);
                });

                // Back on the UI thread here.
                UpdateCard(tool, isInstalled, path, version);
            }
            catch
            {
                // Leave the card as it is.
            }
        }

        private async Task LoadToolStatesAsync()
        {
            if (_isLoadingStates)
                return;

            _isLoadingStates = true;
            RefreshStatusButton.IsEnabled = false;
            RefreshRing.IsActive = true;
            try
            {
                foreach (var tool in _tools)
                    await RefreshToolCardAsync(tool);
            }
            finally
            {
                RefreshRing.IsActive = false;
                RefreshStatusButton.IsEnabled = true;
                _isLoadingStates = false;
            }
        }

        private void UpdateCard(ToolDefinition tool, bool isInstalled, string? launchPath, string? version = null)
        {
            if (!_cardControls.TryGetValue(tool.ToolKey, out var ctrl))
                return;
            var loc = LocalizationService.Instance;
            ctrl.StatusText.Text = isInstalled ? loc["Status_Installed"] : loc["Status_NotInstalled"];
            if (version != null || !isInstalled)
                ctrl.VersionText.Text = !string.IsNullOrEmpty(version) ? string.Format(loc["Tool_VersionFormat"], version) : string.Empty;
            ctrl.VersionText.Visibility = string.IsNullOrEmpty(ctrl.VersionText.Text) ? Visibility.Collapsed : Visibility.Visible;
            ctrl.InstallBtn.Visibility = isInstalled ? Visibility.Collapsed : Visibility.Visible;
            ctrl.OpenBtn.Visibility = !string.IsNullOrEmpty(launchPath) ? Visibility.Visible : Visibility.Collapsed;
            ctrl.OpenBtn.IsEnabled = !string.IsNullOrEmpty(launchPath);
            ctrl.UpdateBtn.Visibility = isInstalled ? Visibility.Visible : Visibility.Collapsed;
            ctrl.UpdateBtn.IsEnabled = isInstalled;
            var showSelectLaunch = isInstalled && string.IsNullOrEmpty(launchPath);
            ctrl.SelectLaunchBtn.Visibility = showSelectLaunch ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BuildToolCards()
        {
            _tools = ToolManagerService.GetTools();
            _cardControls.Clear();
            ToolsStack.Children.Clear();

            var loc = LocalizationService.Instance;

            foreach (var tool in _tools)
            {
                var nameText = new TextBlock
                {
                    Text = loc[tool.DisplayNameKey],
                    FontSize = 18,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.WrapWholeWords
                };
                var riskText = new TextBlock
                {
                    Text = loc[tool.RiskLevelKey],
                    FontSize = 12,
                    Opacity = 0.9,
                    TextWrapping = TextWrapping.WrapWholeWords
                };
                var descText = new TextBlock
                {
                    Text = loc[tool.DescriptionKey],
                    TextWrapping = TextWrapping.WrapWholeWords,
                    Opacity = 0.85,
                    FontSize = 13
                };
                var statusText = new TextBlock
                {
                    Text = loc["Tool_Status_Checking"],
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextWrapping = TextWrapping.WrapWholeWords
                };
                var versionText = new TextBlock
                {
                    FontSize = 12,
                    Opacity = 0.8,
                    Visibility = Visibility.Collapsed
                };

                var installBtn = new Button { Content = loc["Btn_Install"], Visibility = Visibility.Collapsed };
                var openBtn = new Button { Content = loc["Btn_Open"], Visibility = Visibility.Collapsed };
                var updateBtn = new Button { Content = loc["Btn_Update"], Visibility = Visibility.Collapsed };
                var selectLaunchBtn = new Button { Content = loc["Btn_SelectLaunchFile"], Visibility = Visibility.Collapsed };
                var websiteBtn = new Button { Content = loc["Btn_OpenWebsite"] };

                // Screen readers (and tests) need to tell "Install" of one tool from "Install" of another.
                var toolName = loc[tool.DisplayNameKey];
                foreach (var (button, idPrefix) in new[] { (installBtn, "Install_"), (openBtn, "Open_"), (updateBtn, "Update_"), (selectLaunchBtn, "SelectLaunch_"), (websiteBtn, "Website_") })
                {
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, idPrefix + tool.ToolKey);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, button.Content + " — " + toolName);
                }

                installBtn.Click += async (s, e) => await InstallOrUpdateAsync(tool, update: false);
                openBtn.Click += async (s, e) => await OpenToolAsync(tool);
                updateBtn.Click += async (s, e) => await InstallOrUpdateAsync(tool, update: true);
                selectLaunchBtn.Click += async (s, e) => await SelectLaunchFileAsync(tool);
                websiteBtn.Click += (s, e) => OpenWebsite(tool);

                // Main actions on one line, the rarely needed ones on a second line, so nothing gets cut off.
                var mainButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                mainButtons.Children.Add(installBtn);
                mainButtons.Children.Add(openBtn);
                mainButtons.Children.Add(updateBtn);

                var moreButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                moreButtons.Children.Add(websiteBtn);
                moreButtons.Children.Add(selectLaunchBtn);
                moreButtons.Children.Add(new InfoButton
                {
                    Title = loc[tool.DisplayNameKey],
                    Text = loc["Info_Tools_CardButtons"] + (tool.RequiresAdmin ? "\n\n" + loc["Info_Tools_NeedsAdmin"] : string.Empty)
                });

                var cardContent = new StackPanel { Spacing = 8 };
                cardContent.Children.Add(nameText);
                cardContent.Children.Add(riskText);
                cardContent.Children.Add(descText);
                cardContent.Children.Add(statusText);
                cardContent.Children.Add(versionText);
                cardContent.Children.Add(mainButtons);
                cardContent.Children.Add(moreButtons);

                var border = new Border
                {
                    BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextControlBorderBrush"],
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(16),
                    Child = cardContent
                };

                ToolsStack.Children.Add(border);
                _cardControls[tool.ToolKey] = (statusText, versionText, installBtn, openBtn, updateBtn, selectLaunchBtn);
            }
        }

        private async void RefreshStatus_Click(object sender, RoutedEventArgs e)
        {
            await LoadToolStatesAsync();
        }

        private void WhyExternal_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Frame?.Navigate(typeof(WhyExternalToolPage));
            }
            catch
            {
            }
        }

        /// <summary>Installs or updates a tool and shows what happens in a dialog. Never throws.</summary>
        private async Task InstallOrUpdateAsync(ToolDefinition tool, bool update)
        {
            var loc = LocalizationService.Instance;
            try
            {
                // Installer output is technical English text: keep it left-to-right.
                var outputText = new TextBlock
                {
                    Text = string.Empty,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    IsTextSelectionEnabled = true,
                    FlowDirection = FlowDirection.LeftToRight
                };
                var scroll = new ScrollViewer { MaxHeight = 300, Content = outputText };
                var dialog = new ContentDialog
                {
                    Title = update ? loc["Msg_UpdateStarted"] : loc["Msg_InstallStarted"],
                    Content = scroll,
                    CloseButtonText = loc["Btn_Close"],
                    DefaultButton = ContentDialogButton.Close
                };
                // Not awaited: the dialog stays open while the work goes on, and the user may close it early.
                _ = Dialogs.ShowAsync(this, dialog);

                void Append(string line)
                {
                    outputText.Text += line + Environment.NewLine;
                    try { scroll.ChangeView(null, scroll.ScrollableHeight, null); } catch { }
                }

                var statusLine = loc["Msg_InstallProgress"];
                var lastWasProgress = false;
                // Created on the UI thread, so the reports arrive on the UI thread.
                var progress = new Progress<string>(line =>
                {
                    if (ToolManagerService.ContainsProgressBarCharacters(line))
                    {
                        if (!lastWasProgress)
                        {
                            Append(statusLine);
                            lastWasProgress = true;
                        }
                    }
                    else
                    {
                        Append(line);
                        lastWasProgress = false;
                    }
                });

                var result = update
                    ? await _service.UpdateAsync(tool, progress)
                    : await _service.InstallAsync(tool, progress);
                var ok = result.Success || result.Installed;
                if (ok)
                    await _service.RefreshToolStateAsync(tool);

                var doneKey = update ? "Msg_UpdateSucceeded" : "Msg_InstallSucceeded";
                var failedKey = update ? "Msg_UpdateFailed" : "Msg_InstallFailed";
                Append(ok ? loc[doneKey] : loc[failedKey] + " " + (result.Error ?? result.Output));
                dialog.Title = ok ? loc[doneKey] : loc[failedKey];

                await RefreshToolCardAsync(tool);
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc[update ? "Msg_UpdateFailed" : "Msg_InstallFailed"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        private async Task OpenToolAsync(ToolDefinition tool)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var consented = false;
                if (ToolManagerService.RequiresRemoteScriptConsent(tool))
                {
                    // This tool is a script that is downloaded and run each time: the user must agree first.
                    var question = string.Format(loc["Tool_RemoteScript_Confirm_Format"], loc[tool.DisplayNameKey]);
                    if (!await PageActions.ConfirmDestructiveAsync(this, loc["Tool_RemoteScript_Confirm_Title"], question, loc["Tool_RemoteScript_Confirm_Button"]))
                        return;
                    consented = true;
                }

                var session = _service.Open(tool, consented);
                if (session == null)
                    await Dialogs.ShowMessageAsync(this, loc["Msg_ToolLaunchFailed"], loc["Msg_ToolLaunchFailed_Detail"]);
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Msg_ToolLaunchFailed"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        private async Task SelectLaunchFileAsync(ToolDefinition tool)
        {
            var loc = LocalizationService.Instance;
            try
            {
                // The Windows App SDK picker also works when the app runs as administrator.
                var picker = new FileOpenPicker(App.MainWindowInstance!.AppWindow.Id)
                {
                    SuggestedStartLocation = PickerLocationId.ComputerFolder
                };
                picker.FileTypeFilter.Add(".exe");
                var file = await picker.PickSingleFileAsync();
                if (file == null || string.IsNullOrEmpty(file.Path))
                    return;

                var path = file.Path;
                var settings = AppSettingsService.Load();
                settings.CustomToolPaths ??= new Dictionary<string, string>();
                settings.CustomToolPaths[tool.ToolKey] = path;
                AppSettingsService.Save(settings);

                await _service.RefreshToolStateAsync(tool);
                UpdateCard(tool, true, path);
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Title_SomethingWentWrong"], string.Format(loc["Msg_ErrorDetailsFormat"], ex.Message));
            }
        }

        private static void OpenWebsite(ToolDefinition tool)
        {
            if (string.IsNullOrEmpty(tool.WebsiteUrl))
                return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = tool.WebsiteUrl,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private async void OpenLogs_Click(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;
            var path = ToolManagerService.GetToolsLogFolder();
            try
            {
                Directory.CreateDirectory(path);
                if (!Directory.EnumerateFileSystemEntries(path).Any())
                {
                    await Dialogs.ShowMessageAsync(this, loc["Btn_OpenLogs"], loc["Msg_NoLogsYet"]);
                    return;
                }

                if (!PageActions.OpenFolder(path, out var error))
                {
                    await Dialogs.ShowMessageAsync(this, loc["Msg_OpenFolderFailed"],
                        string.Format(loc["Msg_OpenFolderFailed_Detail"], path, error ?? string.Empty));
                }
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(this, loc["Msg_OpenFolderFailed"],
                    string.Format(loc["Msg_OpenFolderFailed_Detail"], path, ex.Message));
            }
        }
    }
}
