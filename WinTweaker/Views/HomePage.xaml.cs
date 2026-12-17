using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using WinTweaker.Controls;
using WinTweaker.Helpers;
using WinTweaker.Models;
using WinTweaker.Services;
using WinTweaker.Tweaks;

namespace WinTweaker.Views
{
    /// <summary>Start page: one-click improvement, what the PC is doing right now, and where to go next.</summary>
    public sealed partial class HomePage : Page
    {
        /// <summary>Improvements switched on by "apply all" in this session, so they can be undone together.</summary>
        private static readonly List<string> AppliedThisSession = new();

        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
        private bool _tickRunning;

        public HomePage()
        {
            InitializeComponent();
            Loaded += HomePage_Loaded;
            Unloaded += (_, _) => _timer.Stop();
            _timer.Tick += Timer_Tick;
        }

        private void HomePage_Loaded(object sender, RoutedEventArgs e)
        {
            var loc = LocalizationService.Instance;

            TitleText.Text = loc["Home_Title"];
            SubtitleText.Text = loc["Home_Subtitle"];

            ApplyAllButton.Content = loc["Home_ApplyAll"];
            AutomationProperties.SetAutomationId(ApplyAllButton, "ApplyAll");
            ApplyAllInfo.Title = loc["Home_ApplyAll"];
            ApplyAllInfo.Text = loc["Help_ApplyRecommended"];
            UndoAllButton.Content = loc["Home_UndoAll"];

            AdminBar.Title = loc["Admin_Bar_Title"];
            AdminBar.Message = loc["Admin_Bar_Text"];
            AdminButton.Content = loc["Admin_Restart_Button"];
            AdminBar.IsOpen = !AdminHelper.IsAdmin;

            LiveTitle.Text = loc["Home_Live_Title"];
            LiveInfo.Title = loc["Home_Live_Title"];
            LiveInfo.Text = loc["Home_Live_Help"];
            CpuLabel.Text = loc["Home_Cpu_Label"];
            RamLabel.Text = loc["Home_Ram_Label"];
            DiskLabel.Text = loc["Home_Disk_Label"];
            CpuCaption.Text = loc["Home_Cpu_Caption"];
            RamCaption.Text = loc["Home_Ram_Caption"];
            DiskCaption.Text = loc["Home_Disk_Caption"];
            AutomationProperties.SetName(CpuTile, CpuLabel.Text);
            AutomationProperties.SetName(RamTile, RamLabel.Text);
            AutomationProperties.SetName(DiskTile, DiskLabel.Text);

            ActionsTitle.Text = loc["Home_Actions_Title"];
            if (ActionsGrid.Children.Count == 0)
            {
                AddAction(0, 0, "\uEC4A", "Nav_Speed", "Card_Speed_Desc", "Speed");
                AddAction(0, 1, "\uEA18", "Nav_Privacy", "Card_Privacy_Desc", "Privacy");
                AddAction(1, 0, "\uE7E8", "Nav_Startup", "Card_Startup_Desc", "Startup");
                AddAction(1, 1, "\uE74D", "Nav_FreeSpace", "Card_FreeSpace_Desc", "FreeSpace");
                AddAction(2, 0, "\uE71D", "Nav_RemoveApps", "Card_RemoveApps_Desc", "RemoveApps");
                AddAction(2, 1, "\uE790", "Nav_Look", "Card_Look_Desc", "Look");
            }

            SafetyText.Text = loc["Home_Safety_Text"];
            SafetyInfo.Title = loc["Home_Safety_Title"];
            SafetyInfo.Text = loc["Home_Safety_Help"];

            UpdateScore();
            _timer.Start();
            Timer_Tick(null, null!);
        }

        private void AddAction(int row, int column, string glyph, string titleKey, string descKey, string tag)
        {
            var card = new NavCard(glyph, titleKey, descKey, tag);
            Grid.SetRow(card, row);
            Grid.SetColumn(card, column);
            ActionsGrid.Children.Add(card);
        }

        // ---------- one-click improvement ----------

        private void UpdateScore()
        {
            var loc = LocalizationService.Instance;
            var all = TweakCatalog.Recommended.ToList();
            var on = all.Count(TweakEngine.IsOn);
            var pending = all.Count(t => !TweakEngine.IsOn(t) && TweakEngine.CanApply(t));
            var percent = all.Count == 0 ? 100 : (int)Math.Round(on * 100.0 / all.Count);

            ScoreRing.Value = percent;
            ScoreText.Text = percent + "%";
            ScoreTitle.Text = percent >= 100 ? loc["Home_Score_Done"]
                : percent >= 60 ? loc["Home_Score_Good"]
                : loc["Home_Score_Low"];
            ScoreDesc.Text = string.Format(loc["Home_Score_Desc"], on, all.Count);
            if (pending == 0 && on < all.Count)
                ScoreDesc.Text += " " + loc["Home_Score_RestNeedAdmin"];

            ApplyAllButton.IsEnabled = pending > 0;
            UndoAllButton.Visibility = AppliedThisSession.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void ApplyAllButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var loc = LocalizationService.Instance;
                var todo = TweakCatalog.Recommended.Where(t => !TweakEngine.IsOn(t) && TweakEngine.CanApply(t)).ToList();
                if (todo.Count == 0)
                    return;

                // Say exactly what is about to change before doing it.
                var text = new StringBuilder(loc["Home_ApplyAll_ConfirmText"]).Append("\n\n");
                foreach (var t in todo)
                    text.Append("•  ").Append(loc[t.TitleKey]).Append('\n');
                text.Append('\n').Append(loc["Home_ApplyAll_ConfirmUndo"]);

                if (!await Dialogs.ConfirmAsync(this, loc["Home_ApplyAll"], text.ToString(), loc["Home_ApplyAll_ConfirmButton"], loc["Btn_Cancel"]))
                    return;

                SetBusy(true);
                var applied = await Task.Run(() => TweakEngine.ApplyMany(todo, true));
                foreach (var id in applied)
                    if (!AppliedThisSession.Contains(id))
                        AppliedThisSession.Add(id);
            }
            catch
            {
                // The score below shows the real state either way.
            }
            finally
            {
                SetBusy(false);
                UpdateScore();
            }
        }

        private async void UndoAllButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var ids = AppliedThisSession.ToList();
                var tweaks = TweakCatalog.All.Where(t => ids.Contains(t.Id)).ToList();
                SetBusy(true);
                await Task.Run(() => TweakEngine.ApplyMany(tweaks, false));
                AppliedThisSession.Clear();
            }
            catch
            {
            }
            finally
            {
                SetBusy(false);
                UpdateScore();
            }
        }

        private void SetBusy(bool busy)
        {
            ApplyBusy.IsActive = busy;
            ApplyBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            ApplyAllButton.IsEnabled = !busy;
            UndoAllButton.IsEnabled = !busy;
        }

        private void AdminButton_Click(object sender, RoutedEventArgs e) => AdminHelper.RestartAsAdmin();

        // ---------- live numbers ----------

        private async void Timer_Tick(object? sender, object e)
        {
            if (_tickRunning)
                return;
            _tickRunning = true;
            try
            {
                var snapshot = await LivePerformanceMonitorService.Instance.GetSnapshotAsync();
                if (IsLoaded)
                    ShowSnapshot(snapshot);
            }
            catch
            {
                // Sensors can fail for a moment; keep the last numbers.
            }
            finally
            {
                _tickRunning = false;
            }
        }

        private void ShowSnapshot(LivePerformanceSnapshot s)
        {
            var loc = LocalizationService.Instance;

            if (s.CpuUsagePercent is double cpu)
            {
                CpuValue.Text = Math.Round(cpu) + "%";
                CpuBar.Value = Math.Clamp(cpu, 0, 100);
                var caption = cpu < 40 ? loc["Home_Cpu_Calm"] : cpu < 80 ? loc["Home_Cpu_Busy"] : loc["Home_Cpu_Max"];
                if (s.CpuTemperatureC is double temp && temp > 0)
                    caption += "  ·  " + string.Format(loc["Home_Cpu_Temp"], Math.Round(temp));
                CpuCaption.Text = caption;
            }

            if (s.RamUsedBytes is long used && s.RamTotalBytes is long total && total > 0)
            {
                var pct = used * 100.0 / total;
                RamValue.Text = Math.Round(pct) + "%";
                RamBar.Value = Math.Clamp(pct, 0, 100);
                RamCaption.Text = string.Format(loc["Home_Ram_Detail"], Gb(used), Gb(total))
                    + "  ·  " + (pct < 80 ? loc["Home_Ram_Ok"] : loc["Home_Ram_Full"]);
            }

            var systemRoot = System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
            var drive = s.Drives?.FirstOrDefault(d => d.Name.StartsWith(systemRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        ?? s.Drives?.FirstOrDefault();
            if (drive != null && drive.TotalBytes > 0)
            {
                var free = drive.TotalBytes - drive.UsedBytes;
                var pct = drive.UsedBytes * 100.0 / drive.TotalBytes;
                DiskValue.Text = string.Format(loc["Home_Disk_Free"], Gb(free));
                DiskBar.Value = Math.Clamp(pct, 0, 100);
                DiskCaption.Text = string.Format(loc["Home_Disk_Detail"], Gb(drive.TotalBytes))
                    + "  ·  " + (pct < 85 ? loc["Home_Disk_Ok"] : loc["Home_Disk_Full"]);
            }
        }

        private static string Gb(long bytes) => (bytes / 1024d / 1024d / 1024d).ToString(bytes >= 10L * 1024 * 1024 * 1024 ? "F0" : "F1", System.Globalization.CultureInfo.InvariantCulture);

        private void CpuTile_Click(object sender, RoutedEventArgs e) => (App.MainWindowInstance as MainWindow)?.NavigateToTag("Cpu");
        private void RamTile_Click(object sender, RoutedEventArgs e) => (App.MainWindowInstance as MainWindow)?.NavigateToTag("Ram");
        private void DiskTile_Click(object sender, RoutedEventArgs e) => (App.MainWindowInstance as MainWindow)?.NavigateToTag("Storage");
    }
}
