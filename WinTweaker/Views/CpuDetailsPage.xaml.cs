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
    public sealed partial class CpuDetailsPage : Page
    {
        private readonly LivePerformanceMonitorService _monitorService = LivePerformanceMonitorService.Instance;
        private readonly DispatcherTimer _timer;

        private readonly List<double> _loadHistory = new();
        private readonly List<double> _tempHistory = new();
        private readonly List<double> _clockHistory = new();
        private readonly List<double> _fanHistory = new();

        private LivePerformanceSnapshot? _lastSnapshot;
        private MachineProfile? _profile;
        private bool _isSampling;
        private bool _isActive;

        public CpuDetailsPage()
        {
            InitializeComponent();

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += TimerOnTick;
            Loaded += CpuDetailsPage_Loaded;
            Unloaded += CpuDetailsPage_Unloaded;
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
                if (_lastSnapshot != null)
                    UpdateFromSnapshot(_lastSnapshot, addToHistory: false);
            });
        }

        private async void CpuDetailsPage_Loaded(object sender, RoutedEventArgs e)
        {
            _isActive = true;
            DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);

            // Subscribe here (and unsubscribe in Unloaded) so the page always follows the current language.
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
            LocalizationService.Instance.PropertyChanged += OnCultureChanged;

            ApplyStaticInfo();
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

        private void CpuDetailsPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _isActive = false;
            _timer.Stop();
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            DetailPageNavigationHelper.GoBackOrToDashboard(this);
        }

        /// <summary>Shows the processor name. "…" is shown until the details are loaded.</summary>
        private void ApplyStaticInfo()
        {
            var loc = LocalizationService.Instance;
            var model = _profile == null
                ? "…"
                : string.IsNullOrWhiteSpace(_profile.CpuName) ? loc["Status_Unknown"] : _profile.CpuName;
            CpuModelText.Text = string.Format(CultureInfo.CurrentUICulture, "{0}: {1}", loc["Label_Model"], model);
            if (_lastSnapshot == null)
                CpuCurrentFreqText.Text = string.Format(CultureInfo.CurrentUICulture, "{0}: {1}", loc["Label_CurrentFrequency"], "…");
        }

        private async void TimerOnTick(object? sender, object e)
        {
            // A slow sample must not overlap with the next one.
            if (_isSampling)
                return;
            _isSampling = true;
            try
            {
                var snapshot = await _monitorService.GetSnapshotAsync();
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

            if (snapshot.CpuUsagePercent.HasValue)
            {
                var load = Math.Clamp(snapshot.CpuUsagePercent.Value, 0, 100);
                CpuLoadText.Text = string.Format(ci, "{0:F0}{1}", load, unitPercent);
                if (addToHistory) AddHistoryValue(_loadHistory, load);
                UpdateStatsLabel(CpuLoadStatsText, _loadHistory, unitPercent);
            }
            else
            {
                CpuLoadText.Text = loc["Gauge_Placeholder"];
                CpuLoadStatsText.Text = loc["Msg_StatsPlaceholder"];
            }

            DrawHistoryWithGrid(CpuLoadHistoryCanvas, _loadHistory, 100);

            if (snapshot.CpuTemperatureC.HasValue)
            {
                var temp = Math.Clamp(snapshot.CpuTemperatureC.Value, 0, 100);
                CpuTempValueText.Text = string.Format(ci, "{0:F0}{1}", temp, unitCelsius);
                CpuTempBarDetails.Value = temp;
                if (addToHistory) AddHistoryValue(_tempHistory, temp);
                UpdateStatsLabel(CpuTempStatsText, _tempHistory, unitCelsius);
            }
            else
            {
                CpuTempValueText.Text = unavailable;
                CpuTempBarDetails.Value = 0;
                CpuTempStatsText.Text = loc["Msg_StatsPlaceholder"];
            }

            DrawHistoryWithGrid(CpuTempHistoryCanvas, _tempHistory, 100);

            if (snapshot.CpuClockMHz.HasValue)
            {
                var clock = Math.Max(0, snapshot.CpuClockMHz.Value);
                CpuClockValueText.Text = string.Format(ci, "{0:F0} {1}", clock, unitMHz);
                CpuClockBarDetails.Value = Math.Min(clock, CpuClockBarDetails.Maximum);
                if (addToHistory) AddHistoryValue(_clockHistory, clock);
                CpuCurrentFreqText.Text = string.Format(ci, "{0}: {1:F0} {2}", loc["Label_CurrentFrequency"], clock, unitMHz);
                UpdateStatsLabel(CpuClockStatsText, _clockHistory, " " + unitMHz);
            }
            else
            {
                CpuClockValueText.Text = unavailable;
                CpuClockBarDetails.Value = 0;
                CpuCurrentFreqText.Text = string.Format(ci, "{0}: {1}", loc["Label_CurrentFrequency"], unknown);
                CpuClockStatsText.Text = loc["Msg_StatsPlaceholder"];
            }

            DrawHistoryWithGrid(CpuClockHistoryCanvas, _clockHistory, 6000);

            if (snapshot.CpuFanRpm.HasValue)
            {
                var fan = Math.Max(0, snapshot.CpuFanRpm.Value);
                CpuFanValueText.Text = string.Format(ci, "{0:F0} {1}", fan, unitRPM);
                CpuFanBarDetails.Value = Math.Min(fan, CpuFanBarDetails.Maximum);
                if (addToHistory) AddHistoryValue(_fanHistory, fan);
                UpdateStatsLabel(CpuFanStatsText, _fanHistory, " " + unitRPM);
            }
            else
            {
                CpuFanValueText.Text = unavailable;
                CpuFanBarDetails.Value = 0;
                CpuFanStatsText.Text = loc["Msg_StatsPlaceholder"];
            }

            DrawHistoryWithGrid(CpuFanHistoryCanvas, _fanHistory, 4000);
        }

        private static void AddHistoryValue(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > 60)
            {
                history.RemoveAt(0);
            }
        }

        private static void UpdateStatsLabel(TextBlock target, List<double> history, string unitSuffix)
        {
            var loc = LocalizationService.Instance;
            var ci = CultureInfo.CurrentUICulture;
            if (history.Count == 0)
            {
                target.Text = loc["Msg_StatsPlaceholder"];
                return;
            }

            var current = history[^1];
            var min = history.Min();
            var max = history.Max();
            var avg = history.Average();

            target.Text = string.Format(ci, loc["Msg_StatsCurrentMinMaxAvgFormat"],
                current.ToString("F0", ci) + unitSuffix,
                min.ToString("F0", ci) + unitSuffix,
                max.ToString("F0", ci) + unitSuffix,
                avg.ToString("F0", ci) + unitSuffix);
        }

        private static void DrawHistoryWithGrid(Canvas canvas, List<double> history, double fixedMax)
        {
            if (history.Count < 2)
            {
                return;
            }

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

            Polyline polyline;
            if (canvas.Tag is Polyline existing)
            {
                polyline = existing;
                polyline.Points.Clear();
            }
            else
            {
                canvas.Children.Clear();

                // Light horizontal grid lines
                var gridBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray) { Opacity = 0.25 };
                for (int i = 0; i <= 2; i++)
                {
                    var y = height * (i / 2.0);
                    var line = new Line
                    {
                        X1 = 0,
                        X2 = width,
                        Y1 = y,
                        Y2 = y,
                        Stroke = gridBrush,
                        StrokeThickness = 1
                    };
                    canvas.Children.Add(line);
                }

                // A fixed blue is readable on both the dark and the light background
                // (the app-level text brush stays black when only the window is switched to dark).
                Brush strokeBrush = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue);

                polyline = new Polyline
                {
                    Stroke = strokeBrush,
                    StrokeThickness = 1.8
                };

                canvas.Children.Add(polyline);
                canvas.Tag = polyline;
            }

            var max = fixedMax <= 0 ? 1 : fixedMax;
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
        }
    }
}
