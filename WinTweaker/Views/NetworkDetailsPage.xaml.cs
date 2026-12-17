using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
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
    public sealed partial class NetworkDetailsPage : Page
    {
        // Shared singleton service instance for network monitoring
        private static readonly LivePerformanceMonitorService SharedMonitor = LivePerformanceMonitorService.Instance;
        private readonly DispatcherTimer _timer;

        private readonly List<double> _downloadHistory = new();
        private readonly List<double> _uploadHistory = new();
        private double _peakBytesPerSec;
        private LivePerformanceSnapshot? _lastSnapshot;
        private (string? Adapter, string? Connection, string? Ip)? _adapterInfo;
        private bool _isSampling;
        private bool _isActive;

        public NetworkDetailsPage()
        {
            InitializeComponent();

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += TimerOnTick;
            Loaded += NetworkDetailsPage_Loaded;
            Unloaded += NetworkDetailsPage_Unloaded;
        }

        private async void NetworkDetailsPage_Loaded(object? sender, RoutedEventArgs e)
        {
            _isActive = true;
            DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);

            // Subscribe here (and unsubscribe in Unloaded) so the page always follows the current language.
            LocalizationService.Instance.PropertyChanged -= OnCultureChanged;
            LocalizationService.Instance.PropertyChanged += OnCultureChanged;

            ApplyStaticInfo();
            ApplySpeedTexts(_lastSnapshot);
            _timer.Start();

            try
            {
                // Asking Windows for the network devices can be slow: keep it off the UI thread.
                _adapterInfo = await Task.Run(() => ReadAdapterInfo());
            }
            catch
            {
                _adapterInfo = (null, null, null);
            }
            ApplyStaticInfo();
        }

        private void NetworkDetailsPage_Unloaded(object? sender, RoutedEventArgs e)
        {
            _isActive = false;
            _timer.Stop();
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
                ApplyStaticInfo();
                ApplySpeedTexts(_lastSnapshot);
            });
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            DetailPageNavigationHelper.GoBackOrToDashboard(this);
        }

        /// <summary>Finds the network device that is connected right now. Runs on a background thread.</summary>
        private static (string? Adapter, string? Connection, string? Ip) ReadAdapterInfo()
        {
            var activeInterface = NetworkInterface
                .GetAllNetworkInterfaces()
                .FirstOrDefault(ni =>
                    ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback);

            if (activeInterface == null)
                return (null, null, null);

            string? ip = null;
            try
            {
                var addr = activeInterface.GetIPProperties().UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                if (addr != null)
                    ip = addr.Address.ToString();
            }
            catch
            {
            }

            return (activeInterface.Name, activeInterface.Description, ip);
        }

        /// <summary>Shows the connection details. "…" is shown until they are loaded.</summary>
        private void ApplyStaticInfo()
        {
            var loc = LocalizationService.Instance;
            var unknown = loc["Status_Unknown"];

            string Value(string? text) => _adapterInfo == null ? "…" : string.IsNullOrWhiteSpace(text) ? unknown : text;

            ConnectionNameText.Text = string.Format(loc["Net_ConnectionFormat"], Value(_adapterInfo?.Adapter));
            AdapterNameText.Text = string.Format(loc["Net_AdapterFormat"], Value(_adapterInfo?.Connection));
            IpAddressText.Text = string.Format(loc["Net_IpFormat"], Value(_adapterInfo?.Ip));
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
                    UpdateFromSnapshot(snapshot);
            }
            catch
            {
            }
            finally
            {
                _isSampling = false;
            }
        }

        /// <summary>Writes the texts of the summary card in the current language.</summary>
        private void ApplySpeedTexts(LivePerformanceSnapshot? snapshot)
        {
            var loc = LocalizationService.Instance;
            var downText = snapshot?.NetworkDownloadBytesPerSec != null
                ? FormatBytesPerSecond(snapshot.NetworkDownloadBytesPerSec.Value)
                : "-";
            var upText = snapshot?.NetworkUploadBytesPerSec != null
                ? FormatBytesPerSecond(snapshot.NetworkUploadBytesPerSec.Value)
                : "-";

            DownloadValueText.Text = $"↓ {downText}";
            UploadValueText.Text = $"↑ {upText}";

            DownloadSummaryText.Text = string.Format(loc["Net_DownloadFormat"], downText);
            UploadSummaryText.Text = string.Format(loc["Net_UploadFormat"], upText);
            PeakSummaryText.Text = string.Format(loc["Net_PeakFormat"], _peakBytesPerSec > 0 ? FormatBytesPerSecond(_peakBytesPerSec) : "-");

            var topApp = string.IsNullOrWhiteSpace(snapshot?.NetworkTopProcessName) ? "-" : snapshot!.NetworkTopProcessName;
            TopAppText.Text = string.Format(loc["Net_TopAppFormat"], topApp);
        }

        private void UpdateFromSnapshot(LivePerformanceSnapshot snapshot)
        {
            _lastSnapshot = snapshot;

            if (snapshot.NetworkDownloadBytesPerSec.HasValue)
            {
                AddHistoryValue(_downloadHistory, snapshot.NetworkDownloadBytesPerSec.Value);
                _peakBytesPerSec = Math.Max(_peakBytesPerSec, snapshot.NetworkDownloadBytesPerSec.Value);
            }

            if (snapshot.NetworkUploadBytesPerSec.HasValue)
            {
                AddHistoryValue(_uploadHistory, snapshot.NetworkUploadBytesPerSec.Value);
                _peakBytesPerSec = Math.Max(_peakBytesPerSec, snapshot.NetworkUploadBytesPerSec.Value);
            }

            ApplySpeedTexts(snapshot);
            DrawHistory(NetworkTrafficCanvas, _downloadHistory, _uploadHistory);
        }

        private static void AddHistoryValue(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > 60)
            {
                history.RemoveAt(0);
            }
        }

        private void DrawHistory(Canvas canvas, List<double> downloadHistory, List<double> uploadHistory)
        {
            canvas.Children.Clear();

            if (downloadHistory.Count < 2 && uploadHistory.Count < 2)
            {
                return;
            }

            var downloadBrush = new SolidColorBrush(Microsoft.UI.Colors.SkyBlue);
            var uploadBrush = new SolidColorBrush(Microsoft.UI.Colors.LightGreen);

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

            double maxValue = 0;
            if (downloadHistory.Count > 0)
            {
                maxValue = Math.Max(maxValue, downloadHistory.Max());
            }
            if (uploadHistory.Count > 0)
            {
                maxValue = Math.Max(maxValue, uploadHistory.Max());
            }

            if (maxValue <= 0)
            {
                maxValue = 1;
            }

            // update axis labels based on scale
            AxisMaxText.Text = FormatBytesPerSecond(maxValue);
            AxisMidText.Text = FormatBytesPerSecond(maxValue / 2);
            AxisMinText.Text = "0";

            if (downloadHistory.Count > 1)
            {
                var dlPolyline = BuildPolyline(downloadHistory, width, height, maxValue, downloadBrush);
                canvas.Children.Add(dlPolyline);
            }

            if (uploadHistory.Count > 1)
            {
                var upPolyline = BuildPolyline(uploadHistory, width, height, maxValue, uploadBrush);
                canvas.Children.Add(upPolyline);
            }
        }

        private static Polyline BuildPolyline(List<double> history, double width, double height, double maxValue, Brush brush)
        {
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
                var normalized = Math.Clamp(value / maxValue, 0, 1);
                var y = height - (normalized * height);
                polyline.Points.Add(new Windows.Foundation.Point(x, y));
            }

            return polyline;
        }

        private static string FormatBytesPerSecond(double bytesPerSecond)
        {
            const double mbps = 1024 * 1024;
            const double kbps = 1024;

            if (bytesPerSecond >= mbps)
            {
                return $"{bytesPerSecond / mbps:F1} MB/s";
            }

            if (bytesPerSecond >= kbps)
            {
                return $"{bytesPerSecond / kbps:F1} KB/s";
            }

            return $"{bytesPerSecond:F0} B/s";
        }
    }
}

