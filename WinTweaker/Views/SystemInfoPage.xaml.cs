using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    /// <summary>One drive shown in the "Drives" list.</summary>
    public sealed class SystemDriveRow
    {
        public string Name { get; set; } = string.Empty;
        public string SizeLine { get; set; } = string.Empty;
    }

    public sealed partial class SystemInfoPage : Page
    {
        private MachineProfile? _profile;
        private bool _isActive;

        public SystemInfoPage()
        {
            InitializeComponent();
            Loaded += SystemInfoPage_Loaded;
            Unloaded += SystemInfoPage_Unloaded;
        }

        private async void SystemInfoPage_Loaded(object sender, RoutedEventArgs e)
        {
            _isActive = true;

            // Subscribe here (and unsubscribe in Unloaded) so the page always follows the current language.
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
            LocalizationService.Instance.PropertyChanged += OnCultureChanged;

            if (_profile != null)
            {
                ShowProfile(_profile);
                return;
            }

            LoadingRing.IsActive = true;
            LoadingRing.Visibility = Visibility.Visible;
            try
            {
                // Reading hardware details can take a few seconds; the service does it off the UI thread.
                _profile = await SystemDetectionService.GetMachineProfileAsync();
            }
            catch
            {
                // Detection failed: show "Unknown" everywhere instead of an empty page.
                _profile = new MachineProfile();
            }
            finally
            {
                LoadingRing.IsActive = false;
                LoadingRing.Visibility = Visibility.Collapsed;
            }

            ShowProfile(_profile);
        }

        private void SystemInfoPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _isActive = false;
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
        }

        private void OnCultureChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // The event can come from any thread; texts must be set on the UI thread.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isActive && _profile != null)
                    ShowProfile(_profile);
            });
        }

        private void ShowProfile(MachineProfile profile)
        {
            var loc = LocalizationService.Instance;
            var unknown = loc["Status_Unknown"];

            string Text(string? value) => string.IsNullOrWhiteSpace(value) ? unknown : value;

            OsNameText.Text = Text(profile.OperatingSystemProductName ?? profile.OperatingSystemName);
            OsVersionText.Text = FormatOsVersion(profile, unknown);
            OsProductNameText.Text = Text(profile.OperatingSystemDisplayVersion);
            CpuNameText.Text = Text(profile.CpuName);
            CpuVendorText.Text = Text(profile.CpuVendor);

            PhysicalCoresText.Text = profile.PhysicalCoreCount > 0 ? profile.PhysicalCoreCount.ToString() : unknown;
            LogicalCoresText.Text = profile.LogicalCoreCount > 0 ? profile.LogicalCoreCount.ToString() : unknown;

            TotalMemoryText.Text = profile.TotalMemoryGb.HasValue && profile.TotalMemoryGb.Value > 0
                ? $"{profile.TotalMemoryGb:0.#} GB"
                : unknown;

            SystemDriveTotalText.Text = profile.SystemDriveTotalBytes.HasValue
                ? PageActions.FormatBytes(profile.SystemDriveTotalBytes.Value)
                : unknown;

            SystemDriveFreeText.Text = profile.SystemDriveFreeBytes.HasValue
                ? PageActions.FormatBytes(profile.SystemDriveFreeBytes.Value)
                : unknown;

            TpmPresentText.Text = profile.HasTpm switch
            {
                true => string.IsNullOrWhiteSpace(profile.TpmVersion)
                    ? loc["Common_Yes"]
                    : string.Format(loc["SysInfo_TpmYesFormat"], profile.TpmVersion),
                false => loc["Common_No"],
                _ => unknown
            };

            SecureBootText.Text = profile.IsSecureBootEnabled switch
            {
                true => loc["Common_On"],
                false => loc["Common_Off"],
                _ => unknown
            };

            UefiBootText.Text = profile.IsUefiBoot switch
            {
                true => loc["SysInfo_Uefi"],
                false => loc["SysInfo_LegacyBios"],
                _ => unknown
            };

            if (profile.Drives != null && profile.Drives.Count > 0)
            {
                var rows = new List<SystemDriveRow>();
                foreach (var d in profile.Drives)
                {
                    rows.Add(new SystemDriveRow
                    {
                        Name = d.Name,
                        SizeLine = string.Format(loc["SysInfo_DriveSizeFormat"],
                            PageActions.FormatBytes(d.TotalBytes), PageActions.FormatBytes(d.FreeBytes))
                    });
                }

                DrivesItemsControl.ItemsSource = rows;
                NoDrivesText.Visibility = Visibility.Collapsed;
            }
            else
            {
                DrivesItemsControl.ItemsSource = null;
                NoDrivesText.Visibility = Visibility.Visible;
            }
        }

        private static string FormatOsVersion(MachineProfile profile, string unknown)
        {
            // Same form as "winver": 26300.9711. The internal "10.0." prefix is left out on purpose:
            // Windows 11 still carries it and it makes people think they are on Windows 10.
            if (profile.OperatingSystemBuild > 0)
            {
                var s = profile.OperatingSystemBuild.ToString();
                if (profile.OperatingSystemUBR.HasValue && profile.OperatingSystemUBR.Value > 0)
                    s += "." + profile.OperatingSystemUBR.Value;
                return s;
            }
            return unknown;
        }
    }
}
