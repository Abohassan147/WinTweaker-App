using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    public sealed partial class RamDetailsPage : Page
    {
        private readonly LivePerformanceMonitorService _monitorService = LivePerformanceMonitorService.Instance;
        private readonly DispatcherTimer _usageTimer;
        private readonly List<double> _ramHistory = new();
        private const int LivePollIntervalSeconds = 1;
        private const int HardwareLoadTimeoutSeconds = 8;
        private MachineProfile? _profile;
        private bool _hardwareLoadFinished;
        private bool _isSampling;
        private bool _isActive;

        public RamDetailsPage()
        {
            InitializeComponent();

            _usageTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(LivePollIntervalSeconds)
            };
            _usageTimer.Tick += UsageTimer_Tick;
            Loaded += RamDetailsPage_Loaded;
            Unloaded += RamDetailsPage_Unloaded;
        }

        private async void RamDetailsPage_Loaded(object? sender, RoutedEventArgs e)
        {
            _isActive = true;
            DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);

            // Subscribe here (and unsubscribe in Unloaded) so the page always follows the current language.
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
            LocalizationService.Instance.PropertyChanged += OnCultureChanged;

            var loc = LocalizationService.Instance;
            if (_ramHistory.Count == 0)
            {
                // Placeholders until the first sample arrives.
                RamLoadValueText.Text = "0%";
                UsedText.Text = $"{loc["Label_Used"]}: …";
                AvailableText.Text = $"{loc["Label_Available"]}: …";
            }
            ApplyHardwareInfo();

            // Live values start right away and never wait for the hardware details.
            _usageTimer.Start();

            if (!_hardwareLoadFinished)
                await LoadHardwareAsync();
        }

        private void RamDetailsPage_Unloaded(object? sender, RoutedEventArgs e)
        {
            _isActive = false;
            _usageTimer.Stop();
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
        }

        private void OnCultureChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // The event can come from any thread; texts must be set on the UI thread.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isActive)
                    return;
                DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);
                ApplyHardwareInfo();
            });
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            DetailPageNavigationHelper.GoBackOrToDashboard(this);
        }

        /// <summary>
        /// Reads the memory hardware details once, in the background, and gives up after a few seconds.
        /// The awaits below come back to the UI thread, so the texts and the spinner can be set directly.
        /// </summary>
        private async Task LoadHardwareAsync()
        {
            var failed = false;
            try
            {
                var detection = SystemDetectionService.GetMachineProfileAsync();
                var finished = await Task.WhenAny(detection, Task.Delay(TimeSpan.FromSeconds(HardwareLoadTimeoutSeconds)));
                if (finished == detection)
                {
                    _profile = await detection;
                }
                else
                {
                    Debug.WriteLine("RamDetails: Hardware load timed out.");
                    // Do not leave a late failure unobserved.
                    _ = detection.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                }
            }
            catch (Exception ex)
            {
                failed = true;
                Debug.WriteLine("RamDetails: Hardware load failed: " + ex);
            }

            _hardwareLoadFinished = true;
            LoadingRing.IsActive = false;
            LoadingRing.Visibility = Visibility.Collapsed;
            ApplyHardwareInfo();

            if (failed)
            {
                StatusText.Text = LocalizationService.Instance["Msg_DataLoadFailed"];
                StatusText.Visibility = Visibility.Visible;
            }
        }

        /// <summary>Fills the summary card. "…" while loading, "Not available" when Windows does not report a value.</summary>
        private void ApplyHardwareInfo()
        {
            var loc = LocalizationService.Instance;
            var notAvail = _hardwareLoadFinished ? loc["Status_NotAvailable"] : "…";
            var profile = _profile;
            var anyUnavailable = false;

            string Value(string? text)
            {
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
                anyUnavailable = true;
                return notAvail;
            }

            CapacityText.Text = $"{loc["Label_Capacity"]}: " + Value(
                (profile?.TotalMemoryGb is > 0) ? $"{profile!.TotalMemoryGb!.Value:0.#} GB" : null);
            TypeText.Text = $"{loc["Label_Type"]}: " + Value(profile?.MemoryType);
            DefaultClockText.Text = $"{loc["Label_DefaultClock"]}: " + Value(
                (profile?.MemorySpeedMhz is > 0) ? $"{profile!.MemorySpeedMhz!.Value} MHz" : null);

            string? slots = null;
            if (profile?.SlotsUsed != null)
            {
                var used = profile.SlotsUsed.Value;
                var total = profile.SlotsTotal ?? 0;
                slots = total > 0
                    ? string.Format(loc["Ram_SlotsFormat"], used, total)
                    : used.ToString();
            }
            SlotsText.Text = $"{loc["Label_SlotsUsedTotal"]}: " + Value(slots);

            PartialDataMessage.Visibility = _hardwareLoadFinished && anyUnavailable ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void UsageTimer_Tick(object? sender, object e)
        {
            // A slow sample must not overlap with the next one.
            if (_isSampling)
                return;
            _isSampling = true;
            try
            {
                // No ConfigureAwait(false): the code after the await must run on the UI thread.
                var snapshot = await _monitorService.GetMemoryOnlySnapshotAsync();
                if (_isActive)
                    UpdateFromSnapshot(snapshot);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("RamDetails: Live poll failed: " + ex);
                StatusText.Text = LocalizationService.Instance["Msg_DataLoadFailed"];
                StatusText.Visibility = Visibility.Visible;
            }
            finally
            {
                _isSampling = false;
            }
        }

        private void UpdateFromSnapshot(LivePerformanceSnapshot snapshot)
        {
            var loc = LocalizationService.Instance;
            var notAvail = loc["Status_NotAvailable"];
            var usedLabel = loc["Label_Used"];
            var availLabel = loc["Label_Available"];

            if (snapshot.RamUsagePercent.HasValue)
            {
                var load = Math.Clamp(snapshot.RamUsagePercent.Value, 0, 100);
                RamLoadValueText.Text = $"{load:F0}%";
                AddHistoryValue(_ramHistory, load);
            }
            else
            {
                RamLoadValueText.Text = "0%";
            }

            DrawHistory(RamHistoryCanvas, _ramHistory, 100);

            if (snapshot.RamTotalBytes.HasValue && snapshot.RamUsedBytes.HasValue && snapshot.RamTotalBytes.Value > 0)
            {
                var total = snapshot.RamTotalBytes.Value;
                var used = snapshot.RamUsedBytes.Value;
                var free = total - used;
                if (free < 0) free = 0;

                UsedText.Text = $"{usedLabel}: {PageActions.FormatBytes(used)}";
                AvailableText.Text = $"{availLabel}: {PageActions.FormatBytes(free)}";

                var usedRatio = Math.Clamp(used / (double)total, 0, 1);
                var freeRatio = 1 - usedRatio;

                UsedColumn.Width = new GridLength(usedRatio <= 0 ? 0.01 : usedRatio, GridUnitType.Star);
                FreeColumn.Width = new GridLength(freeRatio <= 0 ? 0.01 : freeRatio, GridUnitType.Star);
            }
            else
            {
                UsedText.Text = $"{usedLabel}: {notAvail}";
                AvailableText.Text = $"{availLabel}: {notAvail}";
            }
        }

        private static void AddHistoryValue(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > 60)
            {
                history.RemoveAt(0);
            }
        }

        private static void DrawHistory(Canvas canvas, List<double> history, double fallbackMax)
        {
            canvas.Children.Clear();

            if (history.Count < 2)
            {
                return;
            }

            // A fixed blue is readable on both the dark and the light background.
            Brush brush = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue);

            var width = canvas.ActualWidth;
            if (width <= 0)
            {
                width = 260;
            }

            var height = canvas.ActualHeight;
            if (height <= 0)
            {
                height = 100;
            }

            var max = history.Max();
            if (max <= 0)
            {
                max = fallbackMax;
            }

            var polyline = new Polyline
            {
                Stroke = brush,
                StrokeThickness = 1.5
            };

            var count = history.Count;
            var stepX = width / Math.Max(1, count - 1);

            for (var i = 0; i < count; i++)
            {
                var value = history[i];
                var x = i * stepX;
                var normalized = Math.Clamp(value / max, 0, 1);
                var y = height - (normalized * height);
                polyline.Points.Add(new Windows.Foundation.Point(x, y));
            }

            canvas.Children.Add(polyline);
        }
    }
}
