using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace WinTweaker.Tweaks
{
    public enum TweakCategory { Speed, Privacy, Look }

    public enum RegHive { CurrentUser, LocalMachine }

    /// <summary>
    /// One registry value a tweak controls.
    /// OnValue / OffValue: int (DWORD) or string (REG_SZ). null means "the value does not exist" (Windows default).
    /// </summary>
    public sealed record RegOp(RegHive Hive, string Path, string Name, object? OnValue, object? OffValue)
    {
        public string Describe()
        {
            var hive = Hive == RegHive.CurrentUser ? "HKCU" : "HKLM";
            var val = OnValue == null ? "(delete)" : OnValue.ToString();
            return $"{hive}\\{Path}  →  {Name} = {val}";
        }
    }

    /// <summary>
    /// A single improvement the user can switch on or off. Text comes from resources:
    /// Tw_{Id}_Title, Tw_{Id}_Desc, Tw_{Id}_Help.
    /// "On" always means "the improvement is applied".
    /// </summary>
    public sealed class TweakDefinition
    {
        public string Id { get; init; } = string.Empty;
        public TweakCategory Category { get; init; }
        /// <summary>Segoe Fluent Icons glyph.</summary>
        public string Glyph { get; init; } = string.Empty;
        public IReadOnlyList<RegOp> Ops { get; init; } = Array.Empty<RegOp>();
        /// <summary>Safe for everyone; included in "apply recommended".</summary>
        public bool Recommended { get; init; }
        /// <summary>Force admin even if only HKCU is written (e.g. policy keys).</summary>
        public bool ForceAdmin { get; init; }
        /// <summary>The change shows up only after File Explorer restarts.</summary>
        public bool NeedsExplorerRestart { get; init; }
        /// <summary>Only meaningful on Windows 11.</summary>
        public bool Windows11Only { get; init; }
        /// <summary>Technical name shown small in the help popup, for people who know the term.</summary>
        public string? TechnicalTerm { get; init; }

        /// <summary>Windows Settings page where the user can do the same by hand if Windows blocks the app (ms-settings:…).</summary>
        public string? ManualSettingsUri { get; init; }

        /// <summary>Custom state reader for tweaks that are not plain registry values.</summary>
        public Func<bool>? CustomIsOn { get; init; }
        /// <summary>Custom apply for tweaks that are not plain registry values. Returns success.</summary>
        public Func<bool, bool>? CustomApply { get; init; }
        public bool CustomNeedsAdmin { get; init; }

        public string TitleKey => $"Tw_{Id}_Title";
        public string DescKey => $"Tw_{Id}_Desc";
        public string HelpKey => $"Tw_{Id}_Help";

        public bool NeedsAdmin
        {
            get
            {
                if (ForceAdmin || CustomNeedsAdmin) return true;
                foreach (var op in Ops)
                    if (op.Hive == RegHive.LocalMachine) return true;
                return false;
            }
        }
    }
}
