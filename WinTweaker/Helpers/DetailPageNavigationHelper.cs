using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Helpers
{
    /// <summary>
    /// Shared logic for detail pages (CPU/GPU/RAM/Network/Storage): back button icon for RTL and navigation.
    /// </summary>
    public static class DetailPageNavigationHelper
    {
        /// <summary>
        /// Updates the back button's arrow icon for RTL (right arrow) or LTR (left arrow).
        /// Call from Loaded and OnCultureChanged. Button content should be a StackPanel with a SymbolIcon as first child.
        /// </summary>
        public static void UpdateBackButtonIcon(Button? backButton)
        {
            if (backButton?.Content is not Panel panel)
                return;

            foreach (var child in panel.Children)
            {
                if (child is SymbolIcon symbolIcon)
                {
                    symbolIcon.Symbol = LocalizationService.Instance.IsRightToLeft
                        ? Symbol.Forward
                        : Symbol.Back;
                    return;
                }
            }
        }

        /// <summary>
        /// Navigates back if possible; otherwise opens the app's home page.
        /// The name is kept for existing callers.
        /// </summary>
        public static void GoBackOrToDashboard(Page page)
        {
            if (page?.Frame == null)
                return;

            try
            {
                if (page.Frame.CanGoBack)
                    page.Frame.GoBack();
                else
                    (App.MainWindowInstance as MainWindow)?.NavigateToTag("Home");
            }
            catch
            {
                // Navigation is best-effort; never crash the page because of it.
            }
        }
    }

    /// <summary>
    /// Small actions shared by the pages: safety backup before a risky change, open a folder,
    /// copy text, size formatting and the "PC summary" text.
    /// </summary>
    public static class PageActions
    {
        /// <summary>
        /// Creates the Windows restore point (once per session, handled by the service) before a risky change.
        /// Call it AFTER the user confirmed. Returns false (and tells the user) when the change must not go on.
        /// </summary>
        public static async Task<bool> EnsureRestorePointAsync(FrameworkElement? owner, string actionName)
        {
            var loc = LocalizationService.Instance;
            try
            {
                var (ok, error) = await Task.Run(() => RestorePointGateService.RequireRestorePointBeforeTweak(actionName));
                if (ok)
                    return true;

                var message = string.IsNullOrWhiteSpace(error)
                    ? loc["Msg_RestorePointFailed"] + "\n\n" + loc["Msg_NoChangesApplied"]
                    : error + "\n\n" + loc["Msg_NoChangesApplied"];
                await Dialogs.ShowMessageAsync(owner, loc["Msg_RestorePointRequired_Title"], message);
                return false;
            }
            catch (Exception ex)
            {
                await Dialogs.ShowMessageAsync(owner, loc["Msg_RestorePointRequired_Title"], ex.Message + "\n\n" + loc["Msg_NoChangesApplied"]);
                return false;
            }
        }

        /// <summary>
        /// "Are you sure?" question for actions that delete or remove something.
        /// Cancel is the default button, so pressing Enter by accident never deletes anything.
        /// </summary>
        public static async Task<bool> ConfirmDestructiveAsync(FrameworkElement? owner, string title, string message, string actionText)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = new ScrollViewer
                {
                    MaxHeight = 420,
                    Content = new TextBlock { Text = message, TextWrapping = TextWrapping.WrapWholeWords, LineHeight = 22 }
                },
                PrimaryButtonText = actionText,
                CloseButtonText = LocalizationService.Instance["Btn_Cancel"],
                DefaultButton = ContentDialogButton.Close
            };
            return await Dialogs.ShowAsync(owner, dialog) == ContentDialogResult.Primary;
        }

        /// <summary>Opens a folder in File Explorer. Returns false when it could not be opened.</summary>
        public static bool OpenFolder(string? path, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path))
                return false;
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Copies text to the clipboard. Returns false when the clipboard is busy.</summary>
        public static bool CopyText(string text)
        {
            try
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(text ?? string.Empty);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Human readable size (GB / MB / KB).</summary>
        public static string FormatBytes(long bytes)
        {
            const double kb = 1024d;
            const double mb = kb * 1024d;
            const double gb = mb * 1024d;
            if (bytes >= gb) return $"{bytes / gb:F1} GB";
            if (bytes >= mb) return $"{bytes / mb:F1} MB";
            if (bytes >= kb) return $"{bytes / kb:F0} KB";
            return $"{Math.Max(0, bytes)} B";
        }

        /// <summary>
        /// Short PC summary a user can paste when asking for help. Kept in English on purpose
        /// so that whoever helps can read it.
        /// </summary>
        public static string BuildPcSummary(MachineProfile profile)
        {
            static string YesNo(bool? value) => value == true ? "Yes" : value == false ? "No" : "Unknown";

            var lines = new[]
            {
                "WinTweaker " + App.VersionString,
                "",
                "Windows: " + (profile.OperatingSystemProductName ?? profile.OperatingSystemName ?? "Windows") + " " + (profile.OperatingSystemDisplayVersion ?? "")
                    + " (build " + profile.OperatingSystemBuild + (profile.OperatingSystemUBR is > 0 ? "." + profile.OperatingSystemUBR : "") + ")",
                "Processor: " + (string.IsNullOrWhiteSpace(profile.CpuName) ? "Unknown" : profile.CpuName),
                "Processor threads: " + profile.LogicalCoreCount,
                "Memory: " + (profile.TotalMemoryGb.HasValue ? $"{profile.TotalMemoryGb:F1} GB" : "Unknown"),
                "Graphics: " + (string.IsNullOrWhiteSpace(profile.GpuName) ? "Unknown" : profile.GpuName),
                "TPM: " + YesNo(profile.HasTpm) + (string.IsNullOrWhiteSpace(profile.TpmVersion) ? "" : " " + profile.TpmVersion),
                "Secure Boot: " + YesNo(profile.IsSecureBootEnabled),
                "UEFI: " + YesNo(profile.IsUefiBoot)
            };
            return string.Join(Environment.NewLine, lines);
        }
    }
}
