using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;
using WinTweaker.Views;

namespace WinTweaker
{
    public sealed partial class MainWindow : Window
    {
        /// <summary>Navigation tag → page (and the parameter the page gets).</summary>
        private static readonly Dictionary<string, (Type Page, object? Parameter)> Routes = new()
        {
            ["Home"] = (typeof(HomePage), null),
            ["Speed"] = (typeof(TweaksPage), "Speed"),
            ["Privacy"] = (typeof(TweaksPage), "Privacy"),
            ["Look"] = (typeof(TweaksPage), "Look"),
            ["Startup"] = (typeof(StartupControlPage), null),
            ["FreeSpace"] = (typeof(TempCleanupPage), null),
            ["RemoveApps"] = (typeof(DebloatPage), null),
            ["Device"] = (typeof(SystemInfoPage), null),
            ["More"] = (typeof(MorePage), null),
            ["Settings"] = (typeof(SettingsPage), null),
            // Reached from cards, not from the side menu:
            ["PowerMode"] = (typeof(PowerPlanManagerPage), null),
            ["Storage"] = (typeof(StorageDetailsPage), null),
            ["Tools"] = (typeof(ToolsHubPage), null),
            ["Overclock"] = (typeof(OverclockingHelperPage), null),
            ["Advanced"] = (typeof(AdvancedPage), null),
            ["Cpu"] = (typeof(CpuDetailsPage), null),
            ["Ram"] = (typeof(RamDetailsPage), null),
            ["Gpu"] = (typeof(GpuDetailsPage), null),
            ["Network"] = (typeof(NetworkDetailsPage), null),
        };

        private bool _syncingSelection;
        private object? _currentParameter;

        public MainWindow()
        {
            InitializeComponent();

            try
            {
                AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 860));
                if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
                {
                    presenter.PreferredMinimumWidth = 900;
                    presenter.PreferredMinimumHeight = 620;
                }
            }
            catch
            {
                // Sizing is cosmetic.
            }

            RootNavigationView.SelectionChanged += RootNavigationView_SelectionChanged;
            RootNavigationView.BackRequested += (_, _) => { if (ContentFrame.CanGoBack) ContentFrame.GoBack(); };
            RootNavigationView.Loaded += MainWindow_Loaded;
            ContentFrame.Navigated += ContentFrame_Navigated;

            ToolManagerService.Instance.SessionStarted += ToolManager_SessionStarted;
            ToolManagerService.Instance.SessionExited += ToolManager_SessionExited;

            SetUpLook();
        }

        /// <summary>App icon, own title bar and the slowly moving background.</summary>
        private void SetUpLook()
        {
            try
            {
                var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
                if (System.IO.File.Exists(iconPath))
                    AppWindow.SetIcon(iconPath);

                ExtendsContentIntoTitleBar = true;
                SetTitleBar(AppTitleBar);
                TitleBarIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/AppIcon.png")) { DecodePixelWidth = 40 };
            }
            catch
            {
                // Looks only; the app works without them.
            }

            RootGrid.ActualThemeChanged += (_, _) => UpdateBackdropImage();
            RootGrid.Loaded += (_, _) =>
            {
                UpdateBackdropImage();
                try
                {
                    // Respect the Windows setting "Animation effects": no motion if the user switched it off.
                    if (new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
                        BackdropStoryboard.Begin();
                }
                catch
                {
                    // A still background is fine.
                }
            };
        }

        private void UpdateBackdropImage()
        {
            try
            {
                var dark = RootGrid.ActualTheme == ElementTheme.Dark;
                BackdropImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(
                    new Uri(dark ? "ms-appx:///Assets/Background-dark.jpg" : "ms-appx:///Assets/Background-light.jpg"));
                // The lights are stronger on the dark picture and very faint on the light one.
                GlowA.Opacity = dark ? 0.34 : 0.16;
                GlowB.Opacity = dark ? 0.30 : 0.14;
            }
            catch
            {
            }
        }

        private IEnumerable<NavigationViewItem> AllNavItems =>
            RootNavigationView.MenuItems.OfType<NavigationViewItem>()
                .Concat(RootNavigationView.FooterMenuItems.OfType<NavigationViewItem>());

        /// <summary>Opens a page by its tag (see <see cref="Routes"/>). Used by cards on Home / More.</summary>
        public void NavigateToTag(string tag)
        {
            if (!Routes.TryGetValue(tag, out var route))
                return;
            if (ContentFrame.CurrentSourcePageType == route.Page && Equals(_currentParameter, route.Parameter))
                return;
            ContentFrame.Navigate(route.Page, route.Parameter);
        }

        private void RootNavigationView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (_syncingSelection)
                return;
            if (args.SelectedItem is NavigationViewItem { Tag: string tag })
            {
                NavigateToTag(tag);
                var settings = AppSettingsService.Load();
                if (settings.RememberLastPage)
                {
                    settings.LastPageTag = tag;
                    AppSettingsService.Save(settings);
                }
            }
        }

        private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
        {
            _currentParameter = e.Parameter;
            RootNavigationView.IsBackEnabled = ContentFrame.CanGoBack;

            // Keep the highlighted menu item in step with the page that is actually shown.
            var match = Routes.FirstOrDefault(r => r.Value.Page == e.SourcePageType && Equals(r.Value.Parameter, e.Parameter)).Key;
            var item = match == null ? null : AllNavItems.FirstOrDefault(i => (i.Tag as string) == match);
            _syncingSelection = true;
            try
            {
                if (item != null)
                    RootNavigationView.SelectedItem = item;
                else if (e.NavigationMode == NavigationMode.New && match != null)
                    RootNavigationView.SelectedItem = null; // a sub page: nothing in the menu is "current"
            }
            finally
            {
                _syncingSelection = false;
            }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            App.ApplyFlowDirection();
            LocalizationService.Instance.PropertyChanged += LocalizationService_PropertyChanged;
            RefreshNavigationMenuLabels();

            var settings = AppSettingsService.Load();
            ApplyFontSize(settings.FontSize ?? "Normal");

            var startTag = "Home";
            if (settings.RememberLastPage && !string.IsNullOrWhiteSpace(settings.LastPageTag) &&
                AllNavItems.Any(i => (i.Tag as string) == settings.LastPageTag!.Trim()))
            {
                startTag = settings.LastPageTag!.Trim();
            }
            NavigateToTag(startTag);
        }

        /// <summary>Applies font size by scaling only the main content (Frame). Nav pane is not scaled so menu text is not cut off.</summary>
        internal void ApplyFontSize(string sizeKey)
        {
            var scale = sizeKey switch
            {
                "Small" => 0.92,
                "Large" => 1.1,
                _ => 1.0
            };
            ContentScaleTransform.ScaleX = scale;
            ContentScaleTransform.ScaleY = scale;
            // Give the scaled content the room it needs instead of clipping it.
            ContentFrame.Width = double.NaN;
            ContentHost.SizeChanged -= ContentHost_SizeChanged;
            ContentHost.SizeChanged += ContentHost_SizeChanged;
            FitFrameToHost();
        }

        private void ContentHost_SizeChanged(object sender, SizeChangedEventArgs e) => FitFrameToHost();

        private void FitFrameToHost()
        {
            var scale = ContentScaleTransform.ScaleX;
            if (ContentHost.ActualWidth <= 0 || scale <= 0)
                return;
            var pad = ContentHost.Padding;
            ContentFrame.Width = Math.Max(0, ContentHost.ActualWidth - pad.Left - pad.Right) / scale;
            ContentFrame.Height = Math.Max(0, ContentHost.ActualHeight - pad.Top - pad.Bottom) / scale;
            ContentFrame.HorizontalAlignment = HorizontalAlignment.Left;
            ContentFrame.VerticalAlignment = VerticalAlignment.Top;
            ContentFrame.RenderTransformOrigin = new Windows.Foundation.Point(0, 0);
        }

        private void LocalizationService_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                App.ApplyFlowDirection();
                RefreshNavigationMenuLabels();

                // Re-create the visible page so every text (also the ones set from code) is in the new language.
                var page = ContentFrame.CurrentSourcePageType;
                if (page != null)
                {
                    ContentFrame.Navigate(page, _currentParameter);
                    if (ContentFrame.BackStackDepth > 0)
                        ContentFrame.BackStack.RemoveAt(ContentFrame.BackStackDepth - 1);
                    RootNavigationView.IsBackEnabled = ContentFrame.CanGoBack;
                }
            });
        }

        private void RefreshNavigationMenuLabels()
        {
            var loc = LocalizationService.Instance;
            HomeNavItem.Content = loc["Nav_Home"];
            ImproveHeader.Content = loc["Nav_Group_Improve"];
            SpeedNavItem.Content = loc["Nav_Speed"];
            PrivacyNavItem.Content = loc["Nav_Privacy"];
            LookNavItem.Content = loc["Nav_Look"];
            StartupNavItem.Content = loc["Nav_Startup"];
            CleanHeader.Content = loc["Nav_Group_Clean"];
            FreeSpaceNavItem.Content = loc["Nav_FreeSpace"];
            RemoveAppsNavItem.Content = loc["Nav_RemoveApps"];
            DeviceHeader.Content = loc["Nav_Group_Device"];
            DeviceNavItem.Content = loc["Nav_Device"];
            MoreNavItem.Content = loc["Nav_More"];
            SettingsNavItem.Content = loc["Nav_Settings"];
            Title = loc["App_Title"];
        }

        // ---------- external tool overlay ----------

        private void ToolManager_SessionStarted(object? sender, ToolRunningSession session)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                var loc = LocalizationService.Instance;
                ToolOverlayTitle.Text = string.Format(loc["Msg_ToolRunning"], loc[session.Tool.DisplayNameKey]);
                ToolOverlayTips.Text = loc[session.Tool.TipsKey];
                ToolOverlayHide.Content = loc["Btn_Hide"];
                ToolOverlayReturn.Content = loc["Btn_ReturnToTools"];
                ToolOverlayStopTracking.Content = loc["Btn_StopTracking"];
                ToolOverlayPanel.Visibility = Visibility.Visible;
            });
        }

        private void ToolManager_SessionExited(object? sender, ToolSessionExitedEventArgs e)
        {
            var session = e.Session;
            var stoppedByUser = e.StoppedByUser;
            DispatcherQueue.TryEnqueue(() =>
            {
                ToolOverlayPanel.Visibility = Visibility.Collapsed;
                var loc = LocalizationService.Instance;
                var settings = AppSettingsService.Load();
                if (settings.AutoReturnAfterToolExit && !stoppedByUser)
                    NavigateToTag("Tools");
                if (settings.ShowSuccessToasts && !stoppedByUser)
                {
                    var msg = string.Format(loc["Msg_ToolExited"], loc[session.Tool.DisplayNameKey]);
                    _ = Dialogs.ShowMessageAsync(Content as FrameworkElement, loc["Msg_ToolExitedToastTitle"], msg);
                }
            });
        }

        private void ToolOverlayHide_Click(object sender, RoutedEventArgs e)
        {
            ToolOverlayPanel.Visibility = Visibility.Collapsed;
        }

        private void ToolOverlayReturn_Click(object sender, RoutedEventArgs e)
        {
            ToolOverlayPanel.Visibility = Visibility.Collapsed;
            NavigateToTag("Tools");
        }

        private void ToolOverlayStopTracking_Click(object sender, RoutedEventArgs e)
        {
            ToolManagerService.Instance.StopTracking();
            ToolOverlayPanel.Visibility = Visibility.Collapsed;
        }
    }
}
