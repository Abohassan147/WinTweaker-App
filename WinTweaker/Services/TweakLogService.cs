using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace WinTweaker.Services
{
    /// <summary>
    /// Shared append-only log for all tweak actions across Debloat, Performance, System Control.
    /// Respects EnableActivityLog and LogRetentionDays from AppSettings.
    /// Timestamps are always UTC, Gregorian, culture-invariant ("yyyy-MM-dd HH:mm:ssZ").
    /// </summary>
    public static class TweakLogService
    {
        private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

        private static readonly string LogFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinTweaker", "TweakLogs");
        private static readonly string LogFile = Path.Combine(LogFolder, "tweak.log");

        /// <summary>Serialises file access (Log is called from UI and worker threads).</summary>
        private static readonly object FileGate = new object();

        // Settings cache: settings.json is not re-read on every log call.
        private static readonly object SettingsGate = new object();
        private static readonly TimeSpan SettingsCacheLifetime = TimeSpan.FromSeconds(5);
        private static bool _cachedLogEnabled = true;
        private static int _cachedRetentionDays = 30;
        private static long _settingsCachedAtTicks = -1;

        public static string GetLogFilePath() => LogFile;
        public static string GetLogFolder() => LogFolder;

        /// <summary>
        /// Forces the next log call to re-read EnableActivityLog / LogRetentionDays from settings.json.
        /// Call after saving settings so a change applies immediately (otherwise it applies within a few seconds).
        /// </summary>
        public static void InvalidateSettingsCache()
        {
            lock (SettingsGate)
            {
                _settingsCachedAtTicks = -1;
            }
        }

        private static void RefreshSettings(bool force)
        {
            lock (SettingsGate)
            {
                var now = Environment.TickCount64;
                if (!force &&
                    _settingsCachedAtTicks >= 0 &&
                    now - _settingsCachedAtTicks < (long)SettingsCacheLifetime.TotalMilliseconds)
                {
                    return;
                }

                try
                {
                    var settings = AppSettingsService.Load();
                    _cachedLogEnabled = settings.EnableActivityLog;
                    _cachedRetentionDays = settings.LogRetentionDays;
                }
                catch
                {
                    _cachedLogEnabled = true;
                }

                _settingsCachedAtTicks = now;
            }
        }

        private static void EnsureFolder()
        {
            try
            {
                if (!Directory.Exists(LogFolder))
                    Directory.CreateDirectory(LogFolder);
            }
            catch { }
        }

        private static bool IsLogEnabled()
        {
            RefreshSettings(force: false);
            lock (SettingsGate)
            {
                return _cachedLogEnabled;
            }
        }

        /// <summary>Keeps one log entry on one line and keeps the " | " column layout intact.</summary>
        private static string Sanitize(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        }

        /// <summary>Append one log line: timestamp, source, action, detail, success/fail, error.</summary>
        public static void Log(string source, string action, string detail, bool success, string? error = null)
        {
            try
            {
                if (!IsLogEnabled()) return;
                EnsureFolder();

                var timestamp = DateTime.UtcNow.ToString(TimestampFormat, CultureInfo.InvariantCulture);
                var line = string.Concat(
                    timestamp, "Z | ",
                    Sanitize(source), " | ",
                    Sanitize(action), " | ",
                    Sanitize(detail), " | ",
                    success ? "OK" : "FAIL", " | ",
                    Sanitize(error),
                    Environment.NewLine);

                lock (FileGate)
                {
                    File.AppendAllText(LogFile, line);
                }
            }
            catch { }
        }

        /// <summary>Read the last N lines from the log file (newest last).</summary>
        public static IReadOnlyList<string> GetLastLogLines(int count = 50)
        {
            if (count <= 0 || !File.Exists(LogFile)) return Array.Empty<string>();
            try
            {
                string[] lines;
                lock (FileGate)
                {
                    lines = File.ReadAllLines(LogFile);
                }
                if (lines.Length <= count) return lines;
                return lines.Skip(lines.Length - count).ToList();
            }
            catch { return Array.Empty<string>(); }
        }

        /// <summary>
        /// Parses the leading "yyyy-MM-dd HH:mm:ss" of a log line as UTC. Returns false for anything else, including
        /// legacy lines written with a non-Gregorian calendar (e.g. Hijri years), which are then kept rather than
        /// being mistaken for centuries-old entries.
        /// </summary>
        private static bool TryParseTimestampUtc(string line, out DateTime utc)
        {
            utc = default;
            if (line.Length < TimestampFormat.Length)
                return false;

            if (!DateTime.TryParseExact(
                    line.Substring(0, TimestampFormat.Length),
                    TimestampFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed))
            {
                return false;
            }

            if (parsed.Year < 2000)
                return false;

            utc = parsed;
            return true;
        }

        /// <summary>Apply retention: delete log entries older than configured days. Call periodically (e.g. on app start).</summary>
        public static void ApplyRetention()
        {
            try
            {
                // Retention is called at startup and right after settings were saved: always use fresh settings.
                RefreshSettings(force: true);
                int days;
                lock (SettingsGate)
                {
                    days = _cachedRetentionDays;
                }

                if (days <= 0 || !File.Exists(LogFile)) return;
                var cutoffUtc = DateTime.UtcNow.AddDays(-days);

                lock (FileGate)
                {
                    var lines = File.ReadAllLines(LogFile);
                    var kept = new List<string>(lines.Length);
                    foreach (var line in lines)
                    {
                        // Lines without a parseable timestamp (continuations, legacy formats) are kept.
                        if (!TryParseTimestampUtc(line, out var utc) || utc >= cutoffUtc)
                            kept.Add(line);
                    }

                    if (kept.Count < lines.Length)
                        File.WriteAllLines(LogFile, kept);
                }
            }
            catch { }
        }
    }
}
