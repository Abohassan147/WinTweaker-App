using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;

namespace WinTweaker.Tweaks
{
    /// <summary>
    /// Every improvement the app offers. Registry targets are the ones Windows 11 (24H2/25H2) honours;
    /// policy keys are used where the plain setting is ignored or protected by Windows.
    /// </summary>
    public static class TweakCatalog
    {
        private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        private static RegOp Cu(string path, string name, object? on, object? off) => new(RegHive.CurrentUser, path, name, on, off);
        private static RegOp Lm(string path, string name, object? on, object? off) => new(RegHive.LocalMachine, path, name, on, off);

        public static IReadOnlyList<TweakDefinition> All { get; } = Build();

        public static IEnumerable<TweakDefinition> For(TweakCategory category)
            => All.Where(t => t.Category == category && TweakEngine.IsSupported(t));

        public static IEnumerable<TweakDefinition> Recommended
            => All.Where(t => t.Recommended && TweakEngine.IsSupported(t));

        private static List<TweakDefinition> Build() => new()
        {
            // ======================= SPEED =======================
            new TweakDefinition
            {
                Id = "NoAnimations", Category = TweakCategory.Speed, Glyph = "", Recommended = false,
                TechnicalTerm = "SPI_SETCLIENTAREAANIMATION, MinAnimate, TaskbarAnimations",
                CustomIsOn = CustomTweaks.AnimationsDisabled,
                CustomApply = CustomTweaks.SetAnimationsDisabled,
                Ops = new[]
                {
                    Cu(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"),
                    Cu(Adv, "TaskbarAnimations", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoTransparency", Category = TweakCategory.Speed, Glyph = "", Recommended = false,
                TechnicalTerm = "EnableTransparency",
                Ops = new[] { Cu(Personalize, "EnableTransparency", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "FasterMenus", Category = TweakCategory.Speed, Glyph = "", Recommended = true,
                TechnicalTerm = "MenuShowDelay",
                Ops = new[] { Cu(@"Control Panel\Desktop", "MenuShowDelay", "100", "400") }
            },
            new TweakDefinition
            {
                Id = "NoGameRecording", Category = TweakCategory.Speed, Glyph = "", Recommended = true,
                TechnicalTerm = "Game DVR (GameDVR_Enabled, AppCaptureEnabled)",
                Ops = new[]
                {
                    Cu(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                    Cu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoUpdateSharing", Category = TweakCategory.Speed, Glyph = "", Recommended = true,
                TechnicalTerm = "Delivery Optimization (DODownloadMode = 0)",
                Ops = new[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, null) }
            },
            new TweakDefinition
            {
                Id = "NoHibernate", Category = TweakCategory.Speed, Glyph = "", Recommended = false,
                TechnicalTerm = "powercfg /hibernate off (hiberfil.sys)",
                CustomNeedsAdmin = true,
                CustomIsOn = CustomTweaks.HibernateDisabled,
                CustomApply = CustomTweaks.SetHibernateDisabled
            },

            // ======================= PRIVACY & ADS =======================
            new TweakDefinition
            {
                Id = "NoStartAds", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "SystemPaneSuggestionsEnabled, SubscribedContent-338388, Start_IrisRecommendations",
                Ops = new[]
                {
                    Cu(Cdm, "SystemPaneSuggestionsEnabled", 0, 1),
                    Cu(Cdm, "SubscribedContent-338388Enabled", 0, 1),
                    Cu(Adv, "Start_IrisRecommendations", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoSilentApps", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "SilentInstalledAppsEnabled, PreInstalledAppsEnabled, OemPreInstalledAppsEnabled",
                Ops = new[]
                {
                    Cu(Cdm, "SilentInstalledAppsEnabled", 0, 1),
                    Cu(Cdm, "PreInstalledAppsEnabled", 0, 1),
                    Cu(Cdm, "OemPreInstalledAppsEnabled", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoTips", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "SoftLandingEnabled, SubscribedContent-338389",
                Ops = new[]
                {
                    Cu(Cdm, "SoftLandingEnabled", 0, 1),
                    Cu(Cdm, "SubscribedContent-338389Enabled", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoSettingsAds", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "SubscribedContent-338393 / 353694 / 353696",
                Ops = new[]
                {
                    Cu(Cdm, "SubscribedContent-338393Enabled", 0, 1),
                    Cu(Cdm, "SubscribedContent-353694Enabled", 0, 1),
                    Cu(Cdm, "SubscribedContent-353696Enabled", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoLockScreenTips", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "RotatingLockScreenOverlayEnabled, SubscribedContent-338387",
                Ops = new[]
                {
                    Cu(Cdm, "RotatingLockScreenOverlayEnabled", 0, 1),
                    Cu(Cdm, "SubscribedContent-338387Enabled", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoFinishSetup", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "SubscribedContent-310093, ScoobeSystemSettingEnabled",
                Ops = new[]
                {
                    Cu(Cdm, "SubscribedContent-310093Enabled", 0, 1),
                    Cu(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "NoExplorerAds", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "ShowSyncProviderNotifications",
                Ops = new[] { Cu(Adv, "ShowSyncProviderNotifications", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "NoAdId", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "Advertising ID",
                Ops = new[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "NoTailored", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "TailoredExperiencesWithDiagnosticDataEnabled",
                Ops = new[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "NoSearchHighlights", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "Search highlights (IsDynamicSearchBoxEnabled)",
                Ops = new[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "NoWebSearch", Category = TweakCategory.Privacy, Glyph = "", Recommended = false, ForceAdmin = true,
                NeedsExplorerRestart = true,
                TechnicalTerm = "DisableSearchBoxSuggestions (policy)",
                Ops = new[] { Cu(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null) }
            },
            new TweakDefinition
            {
                Id = "NoWidgets", Category = TweakCategory.Privacy, Glyph = "", Recommended = false, Windows11Only = true,
                NeedsExplorerRestart = true,
                TechnicalTerm = "Widgets (AllowNewsAndInterests policy)",
                // Newer Windows builds protect this value (UCPD); then the user is sent to the Windows switch instead.
                ManualSettingsUri = "ms-settings:taskbar",
                Ops = new[] { Lm(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null) }
            },
            new TweakDefinition
            {
                Id = "LessDiagnostics", Category = TweakCategory.Privacy, Glyph = "", Recommended = true,
                TechnicalTerm = "Telemetry (AllowTelemetry = 1, required only)",
                Ops = new[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1, null) }
            },

            // ======================= LOOK & FILES =======================
            new TweakDefinition
            {
                Id = "DarkMode", Category = TweakCategory.Look, Glyph = "", Recommended = false,
                TechnicalTerm = "AppsUseLightTheme, SystemUsesLightTheme",
                Ops = new[]
                {
                    Cu(Personalize, "AppsUseLightTheme", 0, 1),
                    Cu(Personalize, "SystemUsesLightTheme", 0, 1)
                }
            },
            new TweakDefinition
            {
                Id = "ShowExtensions", Category = TweakCategory.Look, Glyph = "", Recommended = true,
                TechnicalTerm = "File name extensions (HideFileExt)",
                Ops = new[] { Cu(Adv, "HideFileExt", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "ShowHidden", Category = TweakCategory.Look, Glyph = "", Recommended = false,
                TechnicalTerm = "Hidden items (Hidden = 1)",
                Ops = new[] { Cu(Adv, "Hidden", 1, 2) }
            },
            new TweakDefinition
            {
                Id = "OpenThisPC", Category = TweakCategory.Look, Glyph = "", Recommended = false,
                TechnicalTerm = "LaunchTo = 1",
                Ops = new[] { Cu(Adv, "LaunchTo", 1, 2) }
            },
            new TweakDefinition
            {
                Id = "ClassicMenu", Category = TweakCategory.Look, Glyph = "", Recommended = false, Windows11Only = true,
                NeedsExplorerRestart = true,
                TechnicalTerm = "Classic context menu (CLSID {86ca1aa0-34aa-4e8b-a509-50c905bae2a2})",
                CustomIsOn = CustomTweaks.ClassicMenuEnabled,
                CustomApply = CustomTweaks.SetClassicMenu
            },
            new TweakDefinition
            {
                Id = "TaskbarLeft", Category = TweakCategory.Look, Glyph = "", Recommended = false, Windows11Only = true,
                TechnicalTerm = "TaskbarAl = 0",
                Ops = new[] { Cu(Adv, "TaskbarAl", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "EndTask", Category = TweakCategory.Look, Glyph = "", Recommended = true, Windows11Only = true,
                TechnicalTerm = "TaskbarEndTask",
                Ops = new[] { Cu(Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0) }
            },
            new TweakDefinition
            {
                Id = "ClockSeconds", Category = TweakCategory.Look, Glyph = "", Recommended = false, Windows11Only = true,
                TechnicalTerm = "ShowSecondsInSystemClock",
                Ops = new[] { Cu(Adv, "ShowSecondsInSystemClock", 1, 0) }
            },
            new TweakDefinition
            {
                Id = "HideTaskView", Category = TweakCategory.Look, Glyph = "", Recommended = false,
                TechnicalTerm = "ShowTaskViewButton = 0",
                Ops = new[] { Cu(Adv, "ShowTaskViewButton", 0, 1) }
            },
            new TweakDefinition
            {
                Id = "NoShortcutText", Category = TweakCategory.Look, Glyph = "", Recommended = false,
                NeedsExplorerRestart = true,
                TechnicalTerm = "ShortcutNameTemplate",
                Ops = new[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates", "ShortcutNameTemplate", "%s.lnk", null) }
            },
        };
    }

    /// <summary>Tweaks that are not a plain registry value.</summary>
    internal static class CustomTweaks
    {
        private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        private const uint SPI_SETCLIENTAREAANIMATION = 0x1043;
        private const uint SPIF_UPDATEINIFILE_SENDCHANGE = 0x03;

        public static bool AnimationsDisabled()
        {
            var enabled = 1;
            if (!TweakEngine.Native.SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0))
                return false;
            return enabled == 0;
        }

        public static bool SetAnimationsDisabled(bool disabled)
        {
            var ok = TweakEngine.Native.SystemParametersInfoSet(SPI_SETCLIENTAREAANIMATION, 0, (IntPtr)(disabled ? 0 : 1), SPIF_UPDATEINIFILE_SENDCHANGE);
            // MinAnimate and TaskbarAnimations are plain registry values listed in the catalog,
            // so the engine snapshots and restores them exactly.
            return ok;
        }

        private const string ClassicMenuClsid = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

        public static bool ClassicMenuEnabled()
        {
            using var key = Registry.CurrentUser.OpenSubKey(ClassicMenuClsid + @"\InprocServer32", false);
            return key != null;
        }

        public static bool SetClassicMenu(bool on)
        {
            if (on)
            {
                using var key = Registry.CurrentUser.CreateSubKey(ClassicMenuClsid + @"\InprocServer32", true);
                key.SetValue(string.Empty, string.Empty, RegistryValueKind.String);
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(ClassicMenuClsid, false);
            }
            return ClassicMenuEnabled() == on;
        }

        public static bool HibernateDisabled()
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power", false);
            // When the value was never set, Windows uses its own default (HibernateEnabledDefault).
            var value = key?.GetValue("HibernateEnabled") ?? key?.GetValue("HibernateEnabledDefault");
            return value is int v && v == 0;
        }

        public static bool SetHibernateDisabled(bool disabled)
        {
            var psi = new ProcessStartInfo("powercfg.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/hibernate");
            psi.ArgumentList.Add(disabled ? "off" : "on");
            using var p = Process.Start(psi);
            if (p == null) return false;
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            return p.ExitCode == 0 && HibernateDisabled() == disabled;
        }
    }
}
