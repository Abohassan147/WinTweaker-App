using System;
using System.Collections.Generic;
using System.Globalization;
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
    public sealed partial class GpuDetailsPage : Page
    {
        private static readonly LivePerformanceMonitorService SharedMonitor = LivePerformanceMonitorService.Instance;
        private readonly DispatcherTimer _timer;

        private readonly List<double> _loadHistory = new();
        private readonly List<double> _tempHistory = new();
        private readonly List<double> _clockHistory = new();
        private readonly List<double> _fanHistory = new();

        private LivePerformanceSnapshot? _lastSnapshot;
        private MachineProfile? _profile;
        private bool _isSampling;
        private bool _isActive;

        public GpuDetailsPage()
        {
            InitializeComponent();

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += TimerOnTick;
            Loaded += GpuDetailsPage_Loaded;
            Unloaded += GpuDetailsPage_Unloaded;
        }

        private void OnCultureChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // The event can come from any thread; texts must be set on the UI thread.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isActive)
                    return;
                DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);
                ApplyStaticInfo();
                RefreshPlaceholders();
                if (_lastSnapshot != null)
                    UpdateFromSnapshot(_lastSnapshot, addToHistory: false);
            });
        }

        private async void GpuDetailsPage_Loaded(object sender, RoutedEventArgs e)
        {
            _isActive = true;
            DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);

            // Subscribe here (and unsubscribe in Unloaded) so the page always follows the current language.
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
            LocalizationService.Instance.PropertyChanged += OnCultureChanged;

            ApplyStaticInfo();
            if (_lastSnapshot == null)
                RefreshPlaceholders();
            _timer.Start();

            if (_profile == null)
            {
                try
                {
                    // Hardware detection can take a few seconds; the service does it off the UI thread.
                    _profile = await SystemDetectionService.GetMachineProfileAsync();
                }
                catch
                {
                    // Detection failed: show "Unknown" instead of waiting forever.
                    _profile = new MachineProfile();
                }
                ApplyStaticInfo();
            }
        }

        private void GpuDetailsPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _isActive = false;
            _timer.Stop();
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
        }

        private void RefreshPlaceholders()
        {
            var loc = LocalizationService.Instance;
            GpuLoadMinText.Text = loc["Msg_MinPlaceholder"];
            GpuLoadMaxText.Text = loc["Msg_MaxPlaceholder"];
            GpuLoadAvgText.Text = loc["Msg_AvgPlaceholder"];
            GpuTempMinText.Text = loc["Msg_MinPlaceholder"];
            GpuTempMaxText.Text = loc["Msg_MaxPlaceholder"];
            GpuTempAvgText.Text = loc["Msg_AvgPlaceholder"];
            GpuClockMinText.Text = loc["Msg_MinPlaceholder"];
            GpuClockMaxText.Text = loc["Msg_MaxPlaceholder"];
            GpuClockAvgText.Text = loc["Msg_AvgPlaceholder"];
            GpuFanMinText.Text = loc["Msg_MinPlaceholder"];
            GpuFanMaxText.Text = loc["Msg_MaxPlaceholder"];
            GpuFanAvgText.Text = loc["Msg_AvgPlaceholder"];
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            DetailPageNavigationHelper.GoBackOrToDashboard(this);
        }

        /// <summary>Shows the graphics card name and maker. "…" is shown until the details are loaded.</summary>
        private void ApplyStaticInfo()
        {
            var loc = LocalizationService.Instance;
            var ci = CultureInfo.CurrentUICulture;
            var unknown = loc["Status_Unknown"];
            var name = _profile == null ? "…" : string.IsNullOrWhiteSpace(_profile.GpuName) ? unknown : _profile.GpuName;
            var vendor = _profile == null ? "…" : string.IsNullOrWhiteSpace(_profile.GpuVendor) ? unknown : _profile.GpuVendor;

            GpuNameText.Text = string.Format(ci, "{0}: {1}", loc["Label_GPU"], name);
            GpuVendorText.Text = string.Format(ci, "{0}: {1}", loc["Label_Vendor"], vendor);

            if (_lastSnapshot == null)
            {
                GpuCurrentClockText.Text = string.Format(ci, "{0}: {1}", loc["Label_CurrentClock"], "…");
                GpuTemperatureSummaryText.Text = string.Format(ci, "{0}: {1}", loc["Metric_Temperature"], "…");
                GpuFanSummaryText.Text = string.Format(ci, "{0}: {1}", loc["Label_FanSpeed"], "…");
                GpuLoadSummaryText.Text = string.Format(ci, "{0}: {1}", loc["Label_GpuLoad"], "…");
            }
        }

        private async void TimerOnTick(object? sender, object e)
        {
            // A slow sample must not overlap with the next one.
            if (_isSampling)
                return;
            _isSampling = true;
            try
            {
                var snapshot = await SharedMonitor.GetSnapshotAsync();
                if (_isActive)
                    UpdateFromSnapshot(snapshot, addToHistory: true);
            }
            catch
            {
            }
            finally
            {
                _isSampling = false;
            }
        }

        private void UpdateFromSnapshot(LivePerformanceSnapshot snapshot, bool addToHistory)
        {
            _lastSnapshot = snapshot;
            var loc = LocalizationService.Instance;
            var ci = CultureInfo.CurrentUICulture;
            var unavailable = loc["Status_Unavailable"];
            var unknown = loc["Status_Unknown"];
            var unitPercent = loc["Unit_Percent"];
            var unitCelsius = loc["Unit_Celsius"];
            var unitMHz = loc["Unit_MHz"];
            var unitRPM = loc["Unit_RPM"];

            if (snapshot.GpuUsagePercent.HasValue)
            {
                var load = Math.Clamp(snapshot.GpuUsagePercent.Value, 0, 100);
                GpuLoadText.Text = string.Format(ci, "{0:F0}{1}", load, unitPercent);
                GpuLoadSummaryText.Text = string.Format(ci, "{0}: {1:F0}{2}", loc["Label_GpuLoad"], load, unitPercent);
                if (addToHistory) AddHistoryValue(_loadHistory, load);
            }
            else
            {
                GpuLoadText.Text = loc["Gauge_Placeholder"];
                GpuLoadSummaryText.Text = string.Format(ci, "{0}: {1}", loc["Label_GpuLoad"], unavailable);
            }

            if (snapshot.GpuTemperatureC.HasValue)
            {
                var temp = Math.Clamp(snapshot.GpuTemperatureC.Value, 0, 100);
                GpuTempValueText.Text = string.Format(ci, "{0:F0}{1}", temp, unitCelsius);
                GpuTempBarDetails.Value = temp;
                GpuTemperatureSummaryText.Text = string.Format(ci, "{0}: {1:F0}{2}", loc["Metric_Temperature"], temp, unitCelsius);
                if (addToHistory) AddHistoryValue(_tempHistory, temp);
            }
            else
            {
                GpuTempValueText.Text = unavailable;
                GpuTempBarDetails.Value = 0;
                GpuTemperatureSummaryText.Text = string.Format(ci, "{0}: {1}", loc["Metric_Temperature"], unavailable);
            }

            if (snapshot.GpuClockMHz.HasValue)
            {
                var clock = Math.Max(0, snapshot.GpuClockMHz.Value);
                GpuClockValueText.Text = string.Format(ci, "{0:F0} {1}", clock, unitMHz);
                GpuClockBarDetails.Value = Math.Min(clock, GpuClockBarDetails.Maximum);
                GpuCurrentClockText.Text = string.Format(ci, "{0}: {1:F0} {2}", loc["Label_CurrentClock"], clock, unitMHz);
                if (addToHistory) AddHistoryValue(_clockHistory, clock);
            }
            else
            {
                GpuClockValueText.Text = unavailable;
                GpuClockBarDetails.Value = 0;
                GpuCurrentClockText.Text = string.Format(ci, "{0}: {1}", loc["Label_CurrentClock"], unknown);
            }

            if (snapshot.GpuFanRpm.HasValue)
            {
                var fan = Math.Max(0, snapshot.GpuFanRpm.Value);
                GpuFanValueText.Text = string.Format(ci, "{0:F0} {1}", fan, unitRPM);
                GpuFanBarDetails.Value = Math.Min(fan, GpuFanBarDetails.Maximum);
                GpuFanSummaryText.Text = string.Format(ci, "{0}: {1:F0} {2}", loc["Label_FanSpeed"], fan, unitRPM);
                if (addToHistory) AddHistoryValue(_fanHistory, fan);
            }
            else
            {
                GpuFanValueText.Text = unavailable;
                GpuFanBarDetails.Value = 0;
                GpuFanSummaryText.Text = string.Format(ci, "{0}: {1}", loc["Label_FanSpeed"], unavailable);
            }

            UpdateMetricStats(_loadHistory, GpuLoadMinText, GpuLoadMaxText, GpuLoadAvgText, unitPercent);
            UpdateMetricStats(_tempHistory, GpuTempMinText, GpuTempMaxText, GpuTempAvgText, unitCelsius);
            UpdateMetricStats(_clockHistory, GpuClockMinText, GpuClockMaxText, GpuClockAvgText, " " + unitMHz);
            UpdateMetricStats(_fanHistory, GpuFanMinText, GpuFanMaxText, GpuFanAvgText, " " + unitRPM);
            DrawMetricChart(GpuLoadHistoryCanvas, _loadHistory, 100, Microsoft.UI.Colors.SkyBlue);
            DrawMetricChart(GpuTempHistoryCanvas, _tempHistory, 100, Microsoft.UI.Colors.OrangeRed);
            DrawMetricChart(GpuClockHistoryCanvas, _clockHistory, 6000, Microsoft.UI.Colors.MediumPurple);
            DrawMetricChart(GpuFanHistoryCanvas, _fanHistory, 4000, Microsoft.UI.Colors.MediumSeaGreen);
        }

        private static void AddHistoryValue(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > 60)
            {
                history.RemoveAt(0);
            }
        }

        private static void UpdateMetricStats(
            List<double> history,
            TextBlock minText,
            TextBlock maxText,
            TextBlock avgText,
            string unit)
        {
            var loc = LocalizationService.Instance;
            var ci = CultureInfo.CurrentUICulture;
            if (history.Count == 0)
            {
                minText.Text = loc["Msg_MinPlaceholder"];
                maxText.Text = loc["Msg_MaxPlaceholder"];
                avgText.Text = loc["Msg_AvgPlaceholder"];
                return;
            }

            var min = history.Min();
            var max = history.Max();
            var avg = history.Average();

            minText.Text = string.Format(ci, loc["Msg_MinFormat"], min.ToString("F0", ci) + unit);
            maxText.Text = string.Format(ci, loc["Msg_MaxFormat"], max.ToString("F0", ci) + unit);
            avgText.Text = string.Format(ci, loc["Msg_AvgFormat"], avg.ToString("F0", ci) + unit);
        }

        private static void DrawMetricChart(Canvas canvas, List<double> history, double scaleMax, Windows.UI.Color strokeColor)
        {
            canvas.Children.Clear();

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

            // Grid lines
            var gridBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray) { Opacity = 0.25 };
            for (int i = 0; i <= 4; i++)
            {
                var y = height - (height * i / 4.0);
                var gridLine = new Line
                {
                    X1 = 0,
                    X2 = width,
                    Y1 = y,
                    Y2 = y,
                    Stroke = gridBrush,
                    StrokeThickness = 0.5
                };
                canvas.Children.Add(gridLine);
            }

            if (history.Count < 2 || scaleMax <= 0)
            {
                return;
            }

            var polyline = new Polyline
            {
                Stroke = new SolidColorBrush(strokeColor),
                StrokeThickness = 1.5
            };

            var count = history.Count;
            var stepX = width / Math.Max(1, count - 1);

            for (int i = 0; i < count; i++)
            {
                var v = Math.Clamp(history[i], 0, scaleMax);
                var x = i * stepX;
                var normalized = v / scaleMax;
                var y = height - (normalized * height);
                polyline.Points.Add(new Windows.Foundation.Point(x, y));
            }

            canvas.Children.Add(polyline);
        }
    }
}

