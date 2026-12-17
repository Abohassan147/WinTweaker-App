using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Services;

namespace WinTweaker.Helpers
{
    /// <summary>
    /// One safe way to show dialogs: never throws, never opens two at once,
    /// follows the app language direction, and does nothing if the page is gone.
    /// </summary>
    public static class Dialogs
    {
        private static readonly SemaphoreSlim Gate = new(1, 1);

        /// <summary>Simple message with one close button.</summary>
        public static async Task ShowMessageAsync(FrameworkElement? owner, string title, string message)
        {
            await ShowAsync(owner, title, message, null, LocalizationService.Instance["Btn_OK"]);
        }

        /// <summary>Yes/no question. Returns true only when the user picks the primary button.</summary>
        public static async Task<bool> ConfirmAsync(FrameworkElement? owner, string title, string message, string? primaryText = null, string? closeText = null)
        {
            var loc = LocalizationService.Instance;
            var result = await ShowAsync(owner, title, message, primaryText ?? loc["Btn_Yes"], closeText ?? loc["Btn_Cancel"]);
            return result == ContentDialogResult.Primary;
        }

        /// <summary>Shows any prepared dialog safely (sets XamlRoot, direction and theme).</summary>
        public static async Task<ContentDialogResult> ShowAsync(FrameworkElement? owner, ContentDialog dialog)
        {
            var root = owner?.XamlRoot ?? (App.MainWindowInstance?.Content as FrameworkElement)?.XamlRoot;
            if (root == null)
                return ContentDialogResult.None;

            await Gate.WaitAsync();
            try
            {
                dialog.XamlRoot = root;
                dialog.FlowDirection = LocalizationService.Instance.FlowDirection;
                if (App.MainWindowInstance?.Content is FrameworkElement fe)
                    dialog.RequestedTheme = fe.ActualTheme;
                return await dialog.ShowAsync();
            }
            catch
            {
                return ContentDialogResult.None;
            }
            finally
            {
                Gate.Release();
            }
        }

        private static Task<ContentDialogResult> ShowAsync(FrameworkElement? owner, string title, string message, string? primaryText, string closeText)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = new ScrollViewer
                {
                    MaxHeight = 420,
                    Content = new TextBlock { Text = message, TextWrapping = TextWrapping.WrapWholeWords, LineHeight = 22 }
                },
                CloseButtonText = closeText,
                DefaultButton = primaryText == null ? ContentDialogButton.Close : ContentDialogButton.Primary
            };
            if (primaryText != null)
                dialog.PrimaryButtonText = primaryText;
            return ShowAsync(owner, dialog);
        }
    }
}
