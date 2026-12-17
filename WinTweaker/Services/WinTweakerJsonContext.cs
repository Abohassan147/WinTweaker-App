using System.Collections.Generic;
using System.Text.Json.Serialization;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Source-generated JSON contract for trim-friendly serialization.
    /// Used by AppSettings, PerformanceProfile, PerformanceTweaksState, Debloat export/restore, and TweakBackup.
    /// </summary>
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(AppSettings))]
    [JsonSerializable(typeof(AppxDebloatService.ExportEntry))]
    [JsonSerializable(typeof(List<AppxDebloatService.ExportEntry>))]
    [JsonSerializable(typeof(AppxDebloatService.PsAppxRow))]
    [JsonSerializable(typeof(TweakBackupService.BackupEntry))]
    internal partial class WinTweakerJsonContext : JsonSerializerContext
    {
    }
}
