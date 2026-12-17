using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WinTweaker.Helpers
{
    /// <summary>
    /// Turns technical package names ("Microsoft.ZuneMusic") into the names people see in the Start menu ("Media Player").
    /// </summary>
    public static class AppNames
    {
        private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft.ZuneMusic"] = "Media Player",
            ["Microsoft.ZuneVideo"] = "Movies & TV",
            ["Microsoft.WindowsAlarms"] = "Clock",
            ["Microsoft.WindowsSoundRecorder"] = "Sound Recorder",
            ["Microsoft.WindowsCamera"] = "Camera",
            ["Microsoft.Windows.Photos"] = "Photos",
            ["Microsoft.ScreenSketch"] = "Snipping Tool",
            ["Microsoft.Paint"] = "Paint",
            ["Microsoft.MSPaint"] = "Paint 3D",
            ["Microsoft.WindowsCalculator"] = "Calculator",
            ["Microsoft.WindowsNotepad"] = "Notepad",
            ["Microsoft.WindowsTerminal"] = "Terminal",
            ["Microsoft.WindowsStore"] = "Microsoft Store",
            ["Microsoft.StorePurchaseApp"] = "Store purchases (part of Microsoft Store)",
            ["Microsoft.DesktopAppInstaller"] = "App Installer (needed to install apps)",
            ["Microsoft.GetHelp"] = "Get Help",
            ["Microsoft.Getstarted"] = "Tips",
            ["Microsoft.WindowsFeedbackHub"] = "Feedback Hub",
            ["Microsoft.WindowsMaps"] = "Maps",
            ["Microsoft.BingWeather"] = "Weather",
            ["Microsoft.BingNews"] = "News",
            ["Microsoft.BingSearch"] = "Bing Search",
            ["Microsoft.People"] = "People",
            ["Microsoft.Todos"] = "Microsoft To Do",
            ["Microsoft.MicrosoftStickyNotes"] = "Sticky Notes",
            ["Microsoft.MicrosoftSolitaireCollection"] = "Solitaire & Casual Games",
            ["Microsoft.MicrosoftOfficeHub"] = "Microsoft 365 (Office) app",
            ["Microsoft.OutlookForWindows"] = "Outlook",
            ["microsoft.windowscommunicationsapps"] = "Mail and Calendar",
            ["Microsoft.PowerAutomateDesktop"] = "Power Automate",
            ["Microsoft.YourPhone"] = "Phone Link",
            ["Microsoft.Copilot"] = "Copilot",
            ["Microsoft.Windows.DevHome"] = "Dev Home",
            ["Microsoft.549981C3F5F10"] = "Cortana",
            ["Microsoft.GamingApp"] = "Xbox app",
            ["Microsoft.XboxGamingOverlay"] = "Xbox Game Bar",
            ["Microsoft.XboxGameOverlay"] = "Xbox Game Bar (helper)",
            ["Microsoft.XboxSpeechToTextOverlay"] = "Xbox voice-to-text",
            ["Microsoft.Xbox.TCUI"] = "Xbox sign-in windows",
            ["Microsoft.XboxIdentityProvider"] = "Xbox sign-in (needed for Xbox games)",
            ["Microsoft.GamingServices"] = "Gaming Services (needed for Xbox games)",
            ["MSTeams"] = "Microsoft Teams",
            ["MicrosoftTeams"] = "Microsoft Teams",
            ["Clipchamp.Clipchamp"] = "Clipchamp (video editor)",
            ["MicrosoftCorporationII.QuickAssist"] = "Quick Assist",
            ["MicrosoftCorporationII.WindowsSubsystemForLinux"] = "Windows Subsystem for Linux",
            ["MicrosoftWindows.Client.WebExperience"] = "Widgets (news and weather panel)",
            ["MicrosoftWindows.CrossDevice"] = "Cross-device experience",
            ["Microsoft.HEIFImageExtension"] = "HEIF image support (iPhone photos)",
            ["Microsoft.HEVCVideoExtension"] = "HEVC video support",
            ["Microsoft.WebpImageExtension"] = "WebP image support",
            ["Microsoft.VP9VideoExtensions"] = "VP9 video support",
            ["Microsoft.AV1VideoExtension"] = "AV1 video support",
            ["Microsoft.RawImageExtension"] = "RAW photo support",
            ["Microsoft.WebMediaExtensions"] = "Web media support",
            ["Microsoft.SecHealthUI"] = "Windows Security",
            ["Microsoft.MicrosoftEdge.Stable"] = "Microsoft Edge",
            ["SpotifyAB.SpotifyMusic"] = "Spotify",
            ["AppleInc.AppleDevices"] = "Apple Devices",
            ["OpenAI.ChatGPT-Desktop"] = "ChatGPT",
            ["OpenAI.Codex"] = "Codex",
            ["WinRAR.ShellExtension"] = "WinRAR (right-click menu)",
            ["RealtekSemiconductorCorp.RealtekAudioControl"] = "Realtek Audio Console (sound settings)",
            ["B9ECED6F.ArmouryCrate"] = "ASUS Armoury Crate",
            ["B9ECED6F.ASUSPCAssistant"] = "MyASUS",
            ["NVIDIACorp.NVIDIAControlPanel"] = "NVIDIA Control Panel",
        };

        /// <summary>The name to show; falls back to a cleaned-up version of the technical name.</summary>
        public static string Friendly(string? packageName)
        {
            if (string.IsNullOrWhiteSpace(packageName))
                return string.Empty;
            if (Known.TryGetValue(packageName.Trim(), out var known))
                return known;

            // "Publisher.SomeAppName" -> "Some App Name"; hashes used as publisher ids are dropped.
            var name = packageName.Trim();
            var dot = name.IndexOf('.');
            if (dot > 0 && dot < name.Length - 1)
            {
                var first = name.Substring(0, dot);
                var rest = name.Substring(dot + 1);
                var looksLikeHash = Regex.IsMatch(first, "^[0-9A-F]{6,}$", RegexOptions.IgnoreCase);
                if (looksLikeHash || first.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                    first.EndsWith("Corp", StringComparison.OrdinalIgnoreCase) ||
                    first.EndsWith("Inc", StringComparison.OrdinalIgnoreCase) ||
                    first.StartsWith("MicrosoftCorporation", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("MicrosoftWindows", StringComparison.OrdinalIgnoreCase))
                {
                    name = rest;
                }
            }
            name = name.Replace('.', ' ').Replace('_', ' ');
            name = Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");   // SomeApp -> Some App
            name = Regex.Replace(name, "\\s+", " ").Trim();
            return name.Length == 0 ? packageName : name;
        }
    }
}
