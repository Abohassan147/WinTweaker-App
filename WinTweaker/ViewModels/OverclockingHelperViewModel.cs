using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using WinTweaker.Catalog;
using WinTweaker.Models;
using WinTweaker.Services;

namespace WinTweaker.ViewModels
{
    /// <summary>
    /// View model for the Overclocking Helper page. Tools are filtered by detected hardware.
    /// </summary>
    public class OverclockingHelperViewModel : ViewModelBase
    {
        private readonly ObservableCollection<ToolCardVm> _tools = new();

        public ObservableCollection<ToolCardVm> Tools => _tools;

        public string? CpuSummary { get; private set; }
        public string? GpuSummary { get; private set; }

        /// <summary>
        /// Build tool list data on a background thread (WMI is slow). Call from Task.Run.
        /// </summary>
        public (string? CpuSummary, string? GpuSummary, List<ToolCardVm> Cards) BuildToolListData()
        {
            var profile = HardwareInfoService.GetProfile();
            var loc = LocalizationService.Instance;
            var cpuSummary = FormatCpuSummary(profile);
            var gpuSummary = FormatGpuSummary(profile);
            var cards = new List<ToolCardVm>();
            var definitions = ToolCatalog.Filter(profile);
            foreach (var def in definitions)
            {
                var title = loc[def.TitleKey];
                var desc = loc[def.DescriptionKey];
                var categoryKey = def.Category switch
                {
                    OverclockToolCategory.CPU => "Overclock_Category_CPU",
                    OverclockToolCategory.GPU => "Overclock_Category_GPU",
                    OverclockToolCategory.Monitoring => "Overclock_Category_Monitoring",
                    OverclockToolCategory.StressTest => "Overclock_Category_StressTest",
                    _ => "Overclock_Category_GPU"
                };
                var categoryDisplay = loc[categoryKey];
                var openText = !string.IsNullOrEmpty(def.OpenButtonKey) ? loc[def.OpenButtonKey] : loc["Btn_Open"];
                cards.Add(new ToolCardVm
                {
                    Title = title,
                    Description = desc,
                    CategoryDisplay = categoryDisplay,
                    OpenButtonText = openText,
                    Definition = def
                });
            }
            return (cpuSummary, gpuSummary, cards);
        }

        /// <summary>
        /// Apply pre-built tool list and summaries (call on UI thread after BuildToolListData).
        /// </summary>
        public void ApplyToolList(string? cpuSummary, string? gpuSummary, List<ToolCardVm> cards)
        {
            CpuSummary = cpuSummary;
            GpuSummary = gpuSummary;
            OnPropertyChanged(nameof(CpuSummary));
            OnPropertyChanged(nameof(GpuSummary));
            _tools.Clear();
            foreach (var card in cards)
                _tools.Add(card);
        }

        /// <summary>
        /// Load hardware profile, filter catalog, and fill Tools. Call once when page loads (blocks UI).
        /// </summary>
        public void Load()
        {
            var (cpu, gpu, cards) = BuildToolListData();
            ApplyToolList(cpu, gpu, cards);
        }

        private static string? FormatCpuSummary(HardwareProfile p)
        {
            if (string.IsNullOrEmpty(p.CpuName) && string.IsNullOrEmpty(p.CpuVendor))
                return null;
            if (string.IsNullOrEmpty(p.CpuVendor))
                return p.CpuName;
            return string.Format(CultureInfo.CurrentUICulture, "{0} – {1}", p.CpuVendor, p.CpuName ?? "");
        }

        private static string? FormatGpuSummary(HardwareProfile p)
        {
            if (string.IsNullOrEmpty(p.GpuName) && string.IsNullOrEmpty(p.GpuVendor))
                return null;
            var gpu = string.IsNullOrEmpty(p.GpuVendor) ? p.GpuName : string.Format(CultureInfo.CurrentUICulture, "{0} – {1}", p.GpuVendor, p.GpuName ?? "");
            if (!string.IsNullOrEmpty(p.GpuSubVendorName))
                gpu += " (" + p.GpuSubVendorName + ")";
            return gpu;
        }
    }
}
