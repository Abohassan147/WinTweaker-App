using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Foundation.Collections;
using WinTweaker.Services;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace WinTweaker
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private Window? _window;

        public static Window? MainWindowInstance { get; private set; }

        /// <summary>App version string for About (e.g. 1.0.0.0).</summary>
        public static string VersionString
        {
            get
            {
                try
                {
                    return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
                }
                catch { return "1.0.0"; }
            }
        }

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            // Required for PublishSingleFile: Windows App SDK must know the extraction base directory before any SDK code runs.
            Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory ?? ".");
            RegisterUnhandledExceptionLogging();
            StartupLog("App() start");
            try
            {
                InitializeComponent();
                StartupLog("App() InitializeComponent done");
            }
            catch (Exception ex)
            {
                StartupLog("App() InitializeComponent failed: " + ex);
                throw;
            }
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            StartupLog("OnLaunched start");
            AppSettings? appSettings = null;
            try
            {
                var firstRun = !AppSettingsService.Exists();
                appSettings = AppSettingsService.Load();
                if (firstRun)
                {
                    // First start: follow the Windows language (Arabic / Hebrew / otherwise English).
                    var ui = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                    var region = System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName;
                    appSettings.Language = ui == "ar" || region == "ar" ? "ar" : ui == "he" || region == "he" ? "he" : "en-US";
                    AppSettingsService.Save(appSettings);
                }
                StartupLog("AppSettings loaded");
            }
            catch (Exception ex)
            {
                StartupLog("AppSettingsService.Load failed: " + ex);
                appSettings = new AppSettings();
            }

            try
            {
                LocalizationService.Instance.SetCultureFromLanguageTag(appSettings.Language ?? "en-US");
                StartupLog("Culture set");
            }
            catch (Exception ex)
            {
                StartupLog("SetCultureFromLanguageTag failed: " + ex);
            }

            try { TweakLogService.ApplyRetention(); } catch { }

            try
            {
                _window = new MainWindow();
                MainWindowInstance = _window;
                StartupLog("MainWindow created");
            }
            catch (Exception ex)
            {
                StartupLog("MainWindow creation failed: " + ex);
                throw;
            }

            try
            {
                ApplySavedTheme(appSettings.Theme);
                ApplyFlowDirection();
            }
            catch (Exception ex)
            {
                StartupLog("ApplySavedTheme/ApplyFlowDirection failed: " + ex);
            }

            try
            {
                _window.Activate();
                StartupLog("Window activated");
            }
            catch (Exception ex)
            {
                StartupLog("Window.Activate failed: " + ex);
                throw;
            }
        }

        private void RegisterUnhandledExceptionLogging()
        {
            try
            {
                this.UnhandledException += (_, e) =>
                {
                    StartupLog("UnhandledException: " + (e.Exception?.ToString() ?? "null"));
                    e.Handled = true;
                };
                AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                {
                    var ex = e.ExceptionObject as Exception;
                    StartupLog("AppDomain.UnhandledException: " + (ex?.ToString() ?? e.ExceptionObject?.ToString() ?? "null"));
                };
            }
            catch { }
        }

        private static readonly object _logLock = new object();
        private static void StartupLog(string message)
        {
            try
            {
                // Use AppData to avoid writing next to exe (reduces Defender suspicion; single-file extracts to temp).
                var appDataFolder = AppSettingsService.GetAppDataFolder();
                if (!Directory.Exists(appDataFolder))
                    Directory.CreateDirectory(appDataFolder);
                var path = System.IO.Path.Combine(appDataFolder, "WinTweaker.log");
                var line = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z {message}{Environment.NewLine}";
                lock (_logLock)
                {
                    File.AppendAllText(path, line);
                }
            }
            catch { }
        }

        internal static void ApplySavedTheme(string? themeValue = null)
        {
            try
            {
                if (string.IsNullOrEmpty(themeValue))
                    themeValue = AppSettingsService.Load().Theme;

                var theme = themeValue switch
                {
                    "Light" => ElementTheme.Light,
                    "Dark" => ElementTheme.Dark,
                    _ => ElementTheme.Default
                };

                if (MainWindowInstance?.Content is FrameworkElement rootElement)
                {
                    rootElement.RequestedTheme = theme;
                }
            }
            catch
            {
                // Best-effort only; ignore failures.
            }
        }

        internal static void ApplyFlowDirection()
        {
            try
            {
                if (MainWindowInstance?.Content is FrameworkElement rootElement)
                {
                    rootElement.FlowDirection = LocalizationService.Instance.FlowDirection;
                }
            }
            catch
            {
                // Best-effort only.
            }
        }
    }
}
