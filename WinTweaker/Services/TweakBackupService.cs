using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace WinTweaker.Services
{
    /// <summary>
    /// Saves a snapshot (JSON) before a tweak action for backup and undo.
    /// </summary>
    public static class TweakBackupService
    {
        private static readonly string BackupFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinTweaker", "TweakBackups");

        public static string GetBackupFolder() => BackupFolder;

        private static void EnsureFolder()
        {
            try
            {
                if (!Directory.Exists(BackupFolder))
                    Directory.CreateDirectory(BackupFolder);
            }
            catch { }
        }

        /// <summary>Save a snapshot; returns the backup file path. Snapshot is serialized as JSON.</summary>
        [RequiresUnreferencedCode("Snapshot type is runtime-defined; trimmer cannot analyze JsonSerializer.Serialize(object).")]
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Snapshot is object; actual type varies at runtime.")]
        public static async Task<string> SaveBackupAsync(string source, string action, object snapshot)
        {
            EnsureFolder();
            var safeAction = string.IsNullOrWhiteSpace(action) ? "Change" : action.ReplaceInvalidFileNameChars();
            var path = Path.Combine(BackupFolder, $"{source}_{safeAction}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
            var entry = new BackupEntry
            {
                Source = source,
                Action = action,
                TimestampUtc = DateTime.UtcNow,
                SnapshotJson = JsonSerializer.Serialize(snapshot)
            };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(entry, WinTweakerJsonContext.Default.BackupEntry)).ConfigureAwait(false);
            return path;
        }

        /// <summary>Load a backup file and return the snapshot as T.</summary>
        [RequiresUnreferencedCode("Generic T is not known at trim time; JsonSerializer.Deserialize<T> requires reflection.")]
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "T is generic; actual type varies at runtime.")]
        public static async Task<T?> LoadBackupAsync<T>(string path) where T : class
        {
            if (!File.Exists(path))
                return null;
            try
            {
                var json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
                var entry = JsonSerializer.Deserialize(json, WinTweakerJsonContext.Default.BackupEntry);
                if (entry?.SnapshotJson == null)
                    return null;
                return JsonSerializer.Deserialize<T>(entry.SnapshotJson) as T;
            }
            catch
            {
                return null;
            }
        }

        private static string ReplaceInvalidFileNameChars(this string s)
        {
            var invalid = Path.GetInvalidFileNameChars();
            foreach (var c in invalid)
                s = s.Replace(c, '_');
            return s;
        }

        internal class BackupEntry
        {
            public string Source { get; set; } = "";
            public string Action { get; set; } = "";
            public DateTime TimestampUtc { get; set; }
            public string SnapshotJson { get; set; } = "";
        }
    }
}
