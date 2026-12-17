using System;
using System.Collections.Generic;
using System.Linq;
using WinTweaker.Models;

namespace WinTweaker.Catalog
{
    /// <summary>
    /// Static catalog of overclock/helper tools. Filter by hardware profile to show only relevant tools.
    /// </summary>
    public static class ToolCatalog
    {
        private static readonly List<OverclockToolDefinition> AllTools = new();

        static ToolCatalog()
        {
            var str = StringComparer.OrdinalIgnoreCase;

            // ---- CPU ----
            AllTools.Add(new OverclockToolDefinition
            {
                Id = "intel-xtu",
                TitleKey = "Overclock_CPU_Intel_Title",
                DescriptionKey = "Overclock_CPU_Intel_Desc",
                OpenButtonKey = "Btn_OpenIntelXTU",
                Category = OverclockToolCategory.CPU,
                ActionType = OverclockToolActionType.OpenUrl,
                Url = "https://www.intel.com/content/www/us/en/download/17881/intel-extreme-tuning-utility-intel-xtu.html",
                ShowWhen = p => str.Equals(p.CpuVendor, "Intel")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "ryzen-master",
                TitleKey = "Overclock_CPU_AMD_Title",
                DescriptionKey = "Overclock_CPU_AMD_Desc",
                OpenButtonKey = "Btn_OpenAmdRyzenMaster",
                Category = OverclockToolCategory.CPU,
                ActionType = OverclockToolActionType.OpenUrl,
                Url = "https://www.amd.com/en/resources/support-articles/software/ryzen-master.html",
                ShowWhen = p => str.Equals(p.CpuVendor, "AMD") || (p.CpuName?.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) ?? false)
            });

            // ---- GPU: Vendor ----
            AllTools.Add(new OverclockToolDefinition
            {
                Id = "nvidia-app",
                TitleKey = "Overclock_GPU_Nvidia_Title",
                DescriptionKey = "Overclock_GPU_Nvidia_Desc",
                OpenButtonKey = "Btn_OpenNvidiaApp",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.nvidia.com/en-us/software/nvidia-app/",
                // UI executables only: background services (nvcontainer.exe etc.) must never be used as a launch target.
                OptionalExeCandidates = new List<string> { "NVIDIA App.exe" },
                ShowWhen = p => str.Equals(p.GpuVendor, "NVIDIA")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "msi-afterburner",
                TitleKey = "Overclock_GPU_MSI_Title",
                DescriptionKey = "Overclock_GPU_MSI_Desc",
                OpenButtonKey = "Btn_OpenMSIAfterburner",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.msi.com/Landing/afterburner/graphics-cards",
                OptionalExeCandidates = new List<string> { "MSIAfterburner.exe", "MSI Afterburner.exe" },
                ShowWhen = p => str.Equals(p.GpuVendor, "NVIDIA") || str.Equals(p.GpuVendor, "AMD")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "gpu-z",
                TitleKey = "Overclock_Tool_GPUZ_Title",
                DescriptionKey = "Overclock_Tool_GPUZ_Desc",
                OpenButtonKey = "Btn_OpenGPUZ",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.techpowerup.com/gpuz/",
                OptionalExeCandidates = new List<string> { "GPU-Z.exe" },
                ShowWhen = p => !string.IsNullOrEmpty(p.GpuVendor)
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "amd-adrenalin",
                TitleKey = "Overclock_Tool_AMD_Adrenalin_Title",
                DescriptionKey = "Overclock_Tool_AMD_Adrenalin_Desc",
                OpenButtonKey = "Btn_OpenAMDAdrenalin",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.amd.com/en/support",
                OptionalExeCandidates = new List<string> { "RadeonSoftware.exe" },
                ShowWhen = p => str.Equals(p.GpuVendor, "AMD")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "intel-arc-control",
                TitleKey = "Overclock_Tool_Intel_Arc_Title",
                DescriptionKey = "Overclock_Tool_Intel_Arc_Desc",
                OpenButtonKey = "Btn_OpenIntelArcControl",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.intel.com/content/www/us/en/download/785597/intel-arc-iris-xe-graphics-windows.html",
                OptionalExeCandidates = new List<string> { "Intel Arc Control.exe", "IntelGraphicsCommandCenter.exe" },
                ShowWhen = p => str.Equals(p.GpuVendor, "Intel") || (p.GpuName?.Contains("Arc", StringComparison.OrdinalIgnoreCase) ?? false)
            });

            // ---- GPU: SubVendor (board partner) ----
            AllTools.Add(new OverclockToolDefinition
            {
                Id = "asus-gpu-tweak",
                TitleKey = "Overclock_GPU_ASUS_Title",
                DescriptionKey = "Overclock_GPU_ASUS_Desc",
                OpenButtonKey = "Btn_OpenASUSGPUTweak",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenUrl,
                Url = "https://www.asus.com/supportonly/gpu_tweak_iii/helpdesk_download/",
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "ASUS")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "msi-center",
                TitleKey = "Overclock_Tool_MSI_Center_Title",
                DescriptionKey = "Overclock_Tool_MSI_Center_Desc",
                OpenButtonKey = "Btn_OpenMSICenter",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.msi.com/Landing/msi-center",
                OptionalExeCandidates = new List<string> { "MSI Center.exe", "MSICenter.exe" },
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "MSI")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "aorus-engine",
                TitleKey = "Overclock_Tool_AORUS_Engine_Title",
                DescriptionKey = "Overclock_Tool_AORUS_Engine_Desc",
                OpenButtonKey = "Btn_OpenAORUSEngine",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.gigabyte.com/Support/Utility",
                OptionalExeCandidates = new List<string> { "AORUS Engine.exe", "GigabyteControlCenter.exe" },
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "GIGABYTE")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "sapphire-trixx",
                TitleKey = "Overclock_Tool_Sapphire_TriXX_Title",
                DescriptionKey = "Overclock_Tool_Sapphire_TriXX_Desc",
                OpenButtonKey = "Btn_OpenSapphireTriXX",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.sapphiretech.com/en/software",
                OptionalExeCandidates = new List<string> { "TriXX.exe", "Sapphire TriXX.exe" },
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "SAPPHIRE")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "evga-precision",
                TitleKey = "Overclock_Tool_EVGA_Precision_Title",
                DescriptionKey = "Overclock_Tool_EVGA_Precision_Desc",
                OpenButtonKey = "Btn_OpenEVGAPrecision",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.evga.com/precisionx1/",
                OptionalExeCandidates = new List<string> { "PrecisionX1.exe", "Precision X1.exe" },
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "EVGA")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "zotac-firestorm",
                TitleKey = "Overclock_Tool_Zotac_Firestorm_Title",
                DescriptionKey = "Overclock_Tool_Zotac_Firestorm_Desc",
                OpenButtonKey = "Btn_OpenZotacFirestorm",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.zotac.com/support",
                OptionalExeCandidates = new List<string> { "FireStorm.exe", "ZOTAC FireStorm.exe" },
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "ZOTAC")
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "xfx-speedster",
                TitleKey = "Overclock_Tool_XFX_Title",
                DescriptionKey = "Overclock_Tool_XFX_Desc",
                OpenButtonKey = "Btn_OpenXFX",
                Category = OverclockToolCategory.GPU,
                ActionType = OverclockToolActionType.OpenUrl,
                Url = "https://www.xfxforce.com/support",
                ShowWhen = p => str.Equals(p.GpuSubVendorName, "XFX")
            });

            // ---- Monitoring (always show) ----
            AllTools.Add(new OverclockToolDefinition
            {
                Id = "hwinfo",
                TitleKey = "Overclock_Tool_HWiNFO_Title",
                DescriptionKey = "Overclock_Tool_HWiNFO_Desc",
                OpenButtonKey = "Btn_OpenHWiNFO",
                Category = OverclockToolCategory.Monitoring,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.hwinfo.com/",
                OptionalExeCandidates = new List<string> { "HWiNFO64.exe", "HWiNFO32.exe" },
                ShowWhen = _ => true
            });

            AllTools.Add(new OverclockToolDefinition
            {
                Id = "cpu-z",
                TitleKey = "Overclock_Tool_CPUZ_Title",
                DescriptionKey = "Overclock_Tool_CPUZ_Desc",
                OpenButtonKey = "Btn_OpenCPUZ",
                Category = OverclockToolCategory.Monitoring,
                ActionType = OverclockToolActionType.OpenExeIfInstalledElseUrl,
                Url = "https://www.cpuid.com/softwares/cpu-z.html",
                OptionalExeCandidates = new List<string> { "cpuz_x64.exe", "cpuz_x32.exe", "CPU-Z.exe" },
                ShowWhen = _ => true
            });

            // ---- Stress test (always show) ----
            AllTools.Add(new OverclockToolDefinition
            {
                Id = "memtest86",
                TitleKey = "Overclock_StressTest_Title",
                DescriptionKey = "Overclock_StressTest_Desc",
                OpenButtonKey = "Btn_OpenMemTest86",
                Category = OverclockToolCategory.StressTest,
                ActionType = OverclockToolActionType.OpenUrl,
                Url = "https://memtest.org/",
                ShowWhen = _ => true
            });
        }

        /// <summary>Returns tools that should be shown for the given hardware profile, ordered by category then title.</summary>
        public static IReadOnlyList<OverclockToolDefinition> Filter(HardwareProfile profile)
        {
            if (profile == null)
                return Array.Empty<OverclockToolDefinition>();
            var list = AllTools.Where(t => t.ShowWhen != null && t.ShowWhen(profile)).ToList();
            return list.OrderBy(t => t.Category).ThenBy(t => t.TitleKey).ToList();
        }
    }
}
