using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.Views
{
    public sealed partial class StorageDetailsPage : Page
    {
        private readonly StorageAnalyzerService _analyzerService = new StorageAnalyzerService();
        private readonly List<string> _currentPathStack = new();
        private List<StorageEntry> _allCurrentEntries = new();
        private CancellationTokenSource? _scanCts;
        private string _searchFilter = string.Empty;
        private bool _isScanning;

        public ObservableCollection<StorageEntry> Entries { get; } = new ObservableCollection<StorageEntry>();
        public ObservableCollection<StorageEntry> TopLargestEntries { get; } = new ObservableCollection<StorageEntry>();

        public StorageDetailsPage()
        {
            InitializeComponent();
            Loaded += StorageDetailsPage_Loaded;
            Unloaded += StorageDetailsPage_Unloaded;
        }

        private void StorageDetailsPage_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                DetailPageNavigationHelper.UpdateBackButtonIcon(BackButton);
                LoadDrives();
                PopulateDriveComboBox();
                StorageListView.ItemsSource = Entries;
                TopLargestListView.ItemsSource = TopLargestEntries;
                UpdateAnalyzerEmptyMessage();
            }
            catch
            {
                // The page stays usable even if the drive overview could not be built.
            }
        }

        private void StorageDetailsPage_Unloaded(object sender, RoutedEventArgs e)
        {
            // Stop any size calculation that is still running in the background.
            CancelRunningScan();
        }

        private void CancelRunningScan()
        {
            try
            {
                _scanCts?.Cancel();
            }
            catch
            {
            }
        }

        private void PopulateDriveComboBox()
        {
            var previous = (DriveComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
            DriveComboBox.Items.Clear();
            var drives = _analyzerService.GetFixedDrives();
            foreach (var (name, rootPath) in drives)
            {
                var item = new ComboBoxItem { Content = name, Tag = rootPath };
                DriveComboBox.Items.Add(item);
                if (previous != null && string.Equals(previous, rootPath, StringComparison.OrdinalIgnoreCase))
                    DriveComboBox.SelectedItem = item;
            }
            if (DriveComboBox.SelectedItem == null && DriveComboBox.Items.Count > 0)
                DriveComboBox.SelectedIndex = 0;
        }

        private StorageAnalyzerOptions GetOptions()
        {
            return new StorageAnalyzerOptions
            {
                IncludeHiddenAndSystem = IncludeHiddenSystemCheckBox?.IsChecked == true,
                SkipProtectedFolders = SkipProtectedCheckBox?.IsChecked == true
            };
        }

        private async void AnalyzeButton_Click(object sender, RoutedEventArgs e)
        {
            if (DriveComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string rootPath)
            {
                UpdateAnalyzerEmptyMessage();
                return;
            }

            _currentPathStack.Clear();
            _currentPathStack.Add(rootPath);
            await LoadPathAsync(rootPath);
        }

        private void CancelScanButton_Click(object sender, RoutedEventArgs e)
        {
            CancelRunningScan();
        }

        private void SetScanning(bool scanning)
        {
            _isScanning = scanning;
            AnalyzeButton.Visibility = scanning ? Visibility.Collapsed : Visibility.Visible;
            CancelScanButton.Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
            ScanProgressRing.IsActive = scanning;
            AnalyzeButton.IsEnabled = !scanning;
            DriveComboBox.IsEnabled = !scanning;
        }

        /// <summary>Kept for existing callers: starts loading a folder without waiting for it.</summary>
        private async void LoadFolder(string path)
        {
            await LoadPathAsync(path);
        }

        /// <summary>
        /// Lists a folder and then adds up the sizes of its sub-folders.
        /// Everything that touches the list items runs on the UI thread; only the disk reading runs in the background.
        /// Never throws.
        /// </summary>
        private async Task LoadPathAsync(string path)
        {
            if (string.IsNullOrEmpty(path)) return;

            CancelRunningScan();
            var cts = new CancellationTokenSource();
            _scanCts = cts;
            var token = cts.Token;
            SetScanning(true);

            try
            {
                var options = GetOptions();
                var children = await Task.Run(() => _analyzerService.GetDirectChildren(path, options, token));
                if (token.IsCancellationRequested)
                    return;

                var entries = new List<StorageEntry>(children);
                _allCurrentEntries = entries;
                ApplyFilterAndSort();
                UpdateBreadcrumb();
                UpdateAnalyzerEmptyMessage();
                OpenInExplorerButton.IsEnabled = true;
                AnalyzerBackButton.IsEnabled = _currentPathStack.Count > 1;

                // Folder sizes: the service limits how many run at the same time.
                var sizeTasks = entries
                    .Where(x => x.IsFolder && !x.AccessDenied)
                    .Select(entry => SizeFolderAsync(entry, options, token))
                    .ToList();
                await Task.WhenAll(sizeTasks);

                if (token.IsCancellationRequested || !ReferenceEquals(_allCurrentEntries, entries))
                    return;

                var total = entries.Where(x => x.SizeBytes >= 0).Sum(x => x.SizeBytes);
                if (total > 0)
                {
                    foreach (var entry in entries)
                    {
                        if (entry.SizeBytes >= 0)
                            entry.SetPercentOfParent(100.0 * entry.SizeBytes / total);
                    }
                }

                // Now that all sizes are known, put the biggest items first.
                ApplyFilterAndSort();
            }
            catch (OperationCanceledException)
            {
                // The user cancelled or opened another folder: keep what is shown.
            }
            catch (Exception)
            {
                _allCurrentEntries = new List<StorageEntry>();
                ApplyFilterAndSort();
                UpdateAnalyzerEmptyMessage();
            }
            finally
            {
                // Only the newest scan may switch the "busy" state off.
                if (ReferenceEquals(_scanCts, cts))
                {
                    _scanCts = null;
                    SetScanning(false);
                }
            }
        }

        /// <summary>
        /// Calculates one folder's size. The service writes its result into a private copy on a background thread;
        /// the item shown in the list is only changed here, on the UI thread.
        /// </summary>
        private async Task SizeFolderAsync(StorageEntry entry, StorageAnalyzerOptions options, CancellationToken token)
        {
            var probe = new StorageEntry { Name = entry.Name, FullPath = entry.FullPath, IsFolder = true };
            try
            {
                await Task.Run(() => _analyzerService.CalculateFolderSizeAsync(probe, options, token));
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                probe.AccessDenied = true;
            }

            // Back on the UI thread (no ConfigureAwait(false) above).
            if (!token.IsCancellationRequested)
            {
                if (probe.AccessDenied)
                    entry.AccessDenied = true;
                if (probe.SizeBytes >= 0)
                    entry.SizeBytes = probe.SizeBytes;
            }
            entry.IsCalculating = false;

            if (!token.IsCancellationRequested)
                RefreshTopLargest();
        }

        private void ApplyFilterAndSort()
        {
            var q = _allCurrentEntries.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(_searchFilter))
            {
                var filter = _searchFilter.Trim().ToLowerInvariant();
                q = q.Where(e => (e.Name ?? string.Empty).ToLowerInvariant().Contains(filter));
            }
            var list = q.OrderByDescending(e => e.SizeBytes >= 0 ? e.SizeBytes : 0).ThenByDescending(e => e.IsFolder).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Entries.Clear();
            foreach (var item in list)
                Entries.Add(item);
            RefreshTopLargest();
        }

        private void RefreshTopLargest()
        {
            var top = _allCurrentEntries
                .Where(e => e.SizeBytes >= 0)
                .OrderByDescending(e => e.SizeBytes)
                .Take(10)
                .ToList();
            TopLargestEntries.Clear();
            foreach (var e in top)
                TopLargestEntries.Add(e);
        }

        private void UpdateBreadcrumb()
        {
            BreadcrumbText.Text = _currentPathStack.Count > 0 ? _currentPathStack[_currentPathStack.Count - 1] : string.Empty;
        }

        private void UpdateAnalyzerEmptyMessage()
        {
            if (Entries.Count > 0)
            {
                StorageEmptyMessage.Visibility = Visibility.Collapsed;
                StorageEmptyMessage.Text = string.Empty;
            }
            else
            {
                StorageEmptyMessage.Visibility = Visibility.Visible;
                StorageEmptyMessage.Text = _currentPathStack.Count == 0
                    ? LocalizationService.Instance["StorageAnalyzer_NoDriveSelected"]
                    : LocalizationService.Instance["StorageAnalyzer_NoItems"];
            }
        }

        private void StorageSearchBox_TextChanged(object sender, Microsoft.UI.Xaml.Controls.TextChangedEventArgs e)
        {
            _searchFilter = StorageSearchBox?.Text ?? string.Empty;
            ApplyFilterAndSort();
        }

        private void AnalyzerOption_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || _currentPathStack.Count == 0)
                return;
            var path = _currentPathStack[_currentPathStack.Count - 1];
            _analyzerService.ClearCache();
            LoadFolder(path);
        }

        private void DriveComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // No auto-scan; user clicks Analyze
        }

        private void AnalyzerBackButton_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPathStack.Count <= 1) return;
            _currentPathStack.RemoveAt(_currentPathStack.Count - 1);
            var parentPath = _currentPathStack[_currentPathStack.Count - 1];
            LoadFolder(parentPath);
        }

        private void StorageListView_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (StorageListView.SelectedItem is not StorageEntry entry || !entry.IsFolder || entry.AccessDenied)
                return;
            _currentPathStack.Add(entry.FullPath);
            LoadFolder(entry.FullPath);
        }

        private void OpenInExplorerButton_Click(object sender, RoutedEventArgs e)
        {
            var path = _currentPathStack.Count > 0 ? _currentPathStack[_currentPathStack.Count - 1] : null;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    ArgumentList = { path },
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void StorageListView_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            var listView = (ListView)sender;
            var entry = (e.OriginalSource as FrameworkElement)?.DataContext as StorageEntry;
            if (entry == null && e.OriginalSource is DependencyObject dep)
            {
                var parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(dep);
                while (parent != null)
                {
                    if ((parent as FrameworkElement)?.DataContext is StorageEntry se)
                    {
                        entry = se;
                        break;
                    }
                    parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent);
                }
            }
            if (entry == null) return;

            var flyout = new MenuFlyout();
            var openItem = new MenuFlyoutItem { Text = LocalizationService.Instance["Menu_Open"] };
            openItem.Click += (_, _) =>
            {
                if (entry.IsFolder && !entry.AccessDenied)
                {
                    _currentPathStack.Add(entry.FullPath);
                    LoadFolder(entry.FullPath);
                }
            };
            flyout.Items.Add(openItem);

            var copyPathItem = new MenuFlyoutItem { Text = LocalizationService.Instance["Btn_CopyPath"] };
            copyPathItem.Click += (_, _) =>
            {
                try
                {
                    var package = new DataPackage();
                    package.SetText(entry.FullPath);
                    Clipboard.SetContent(package);
                }
                catch { }
            };
            flyout.Items.Add(copyPathItem);

            var openInExplorerItem = new MenuFlyoutItem { Text = LocalizationService.Instance["Btn_OpenInExplorer"] };
            openInExplorerItem.Click += (_, _) =>
            {
                var pathToOpen = entry.IsFolder ? entry.FullPath : System.IO.Path.GetDirectoryName(entry.FullPath);
                if (string.IsNullOrEmpty(pathToOpen)) return;
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        ArgumentList = { pathToOpen },
                        UseShellExecute = true
                    });
                }
                catch { }
            };
            flyout.Items.Add(openInExplorerItem);

            flyout.ShowAt(listView, e.GetPosition(listView));
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            DetailPageNavigationHelper.GoBackOrToDashboard(this);
        }

        private void LoadDrives()
        {
            DrivesPanel.Children.Clear();
            var loc = LocalizationService.Instance;

            DriveInfo[] drives;
            try
            {
                drives = DriveInfo.GetDrives();
            }
            catch
            {
                var errorText = new TextBlock
                {
                    Text = loc["Msg_NoDrivesDetected"],
                    Opacity = 0.8
                };
                DrivesPanel.Children.Add(errorText);
                return;
            }

            bool any = false;

            foreach (var drive in drives)
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                        continue;
                    any = true;

                    var total = drive.TotalSize;
                    var free = drive.AvailableFreeSpace;
                    var used = total - free;
                    var usagePercent = total > 0 ? Math.Clamp(used * 100.0 / total, 0, 100) : 0;

                    var border = new Border
                    {
                        BorderBrush = (Brush)Application.Current.Resources["TextControlBorderBrush"],
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(12),
                        Margin = new Thickness(0, 0, 0, 4)
                    };

                    var grid = new Grid { ColumnSpacing = 16 };
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var gaugeGrid = new Grid { Width = 90, Height = 90 };
                    var baseEllipse = new Ellipse
                    {
                        Stroke = new SolidColorBrush(Microsoft.UI.Colors.DimGray),
                        StrokeThickness = 8
                    };
                    gaugeGrid.Children.Add(baseEllipse);

                    var arcPath = new Microsoft.UI.Xaml.Shapes.Path
                    {
                        Stroke = new SolidColorBrush(Microsoft.UI.Colors.MediumSeaGreen),
                        StrokeThickness = 8,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round
                    };
                    var arcSegment = new Microsoft.UI.Xaml.Media.ArcSegment
                    {
                        Size = new Windows.Foundation.Size(38, 38),
                        Point = new Windows.Foundation.Point(45, 8),
                        SweepDirection = SweepDirection.Clockwise,
                        IsLargeArc = false
                    };
                    var figure = new Microsoft.UI.Xaml.Media.PathFigure
                    {
                        StartPoint = new Windows.Foundation.Point(45, 8),
                        IsClosed = false
                    };
                    figure.Segments.Add(arcSegment);
                    var geometry = new Microsoft.UI.Xaml.Media.PathGeometry();
                    geometry.Figures.Add(figure);
                    arcPath.Data = geometry;
                    gaugeGrid.Children.Add(arcPath);

                    var gaugeTextPanel = new StackPanel
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Spacing = 2
                    };
                    gaugeTextPanel.Children.Add(new TextBlock
                    {
                        Text = $"{usagePercent:F0}%",
                        FontSize = 18,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                    gaugeTextPanel.Children.Add(new TextBlock
                    {
                        Text = loc["Storage_UsedLabel"],
                        FontSize = 12,
                        Opacity = 0.8,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                    gaugeGrid.Children.Add(gaugeTextPanel);
                    UpdateRadialGauge(arcSegment, usagePercent, 45, 45, 38);
                    grid.Children.Add(gaugeGrid);

                    var detailsPanel = new StackPanel
                    {
                        Spacing = 3,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(detailsPanel, 1);

                    detailsPanel.Children.Add(new TextBlock
                    {
                        Text = drive.Name,
                        FontSize = 18,
                        FontWeight = FontWeights.SemiBold,
                        FlowDirection = FlowDirection.LeftToRight
                    });
                    detailsPanel.Children.Add(new TextBlock
                    {
                        Text = string.Format(loc["Msg_UsedFormat"], PageActions.FormatBytes(used), PageActions.FormatBytes(total)),
                        Opacity = 0.95,
                        TextWrapping = TextWrapping.WrapWholeWords
                    });
                    detailsPanel.Children.Add(new TextBlock
                    {
                        Text = string.Format(loc["Storage_FreeFormat"], PageActions.FormatBytes(free)),
                        Opacity = 0.85,
                        TextWrapping = TextWrapping.WrapWholeWords
                    });
                    if (!string.IsNullOrWhiteSpace(drive.VolumeLabel))
                    {
                        detailsPanel.Children.Add(new TextBlock
                        {
                            Text = string.Format(loc["Storage_DriveNameFormat"], drive.VolumeLabel),
                            Opacity = 0.7,
                            TextWrapping = TextWrapping.WrapWholeWords
                        });
                    }

                    grid.Children.Add(detailsPanel);
                    border.Child = grid;
                    DrivesPanel.Children.Add(border);
                }
                catch { }
            }

            if (!any)
            {
                DrivesPanel.Children.Add(new TextBlock
                {
                    Text = loc["Msg_NoDrivesDetected"],
                    Opacity = 0.8
                });
            }
        }

        private static void UpdateRadialGauge(ArcSegment arcSegment, double percent, double centerX, double centerY, double radius)
        {
            const double startAngleDeg = -90;
            static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
            var value = Math.Clamp(percent, 0, 100);
            var normalized = value / 100.0;
            if (normalized <= 0)
            {
                var startRad = ToRadians(startAngleDeg);
                arcSegment.Point = new Windows.Foundation.Point(centerX + radius * Math.Cos(startRad), centerY + radius * Math.Sin(startRad));
                arcSegment.IsLargeArc = false;
                return;
            }
            if (normalized >= 0.999) normalized = 0.999;
            var angleDeg = startAngleDeg + normalized * 360.0;
            var angleRad = ToRadians(angleDeg);
            arcSegment.Point = new Windows.Foundation.Point(centerX + radius * Math.Cos(angleRad), centerY + radius * Math.Sin(angleRad));
            arcSegment.IsLargeArc = normalized > 0.5;
        }
    }
}
