using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    public class StartupControlService
    {
        private const string HkcuRunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string HklmRunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private const string BackupRootKeyPath = @"Software\WinTweaker\StartupBackup";
        private const string BackupRunKeyPath = BackupRootKeyPath + @"\Run";

        private static readonly string UserStartupFolder =
            Environment.GetFolderPath(Environment.SpecialFolder.Startup);

        private static readonly string CommonStartupFolder =
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);

        private static readonly string UserStartupBackupFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinTweaker", "StartupBackup", "UserStartup");

        /// <summary>
        /// Scan current startup items from all supported locations and return unified list.
        /// Also takes into account items disabled by WinTweaker via backup locations.
        /// </summary>
        public IReadOnlyList<StartupControlItem> ScanStartupItems()
        {
            var items = new List<StartupControlItem>();

            try
            {
                ScanHkcuRun(items);
            }
            catch
            {
                // Ignore this source on failure.
            }

            try
            {
                ScanHkcuBackup(items);
            }
            catch
            {
            }

            try
            {
                ScanHklmRun(items);
            }
            catch
            {
            }

            try
            {
                ScanUserStartup(items);
            }
            catch
            {
            }

            try
            {
                ScanUserStartupBackup(items);
            }
            catch
            {
            }

            try
            {
                ScanCommonStartup(items);
            }
            catch
            {
            }

            return items;
        }

        /// <summary>
        /// Disable a modifiable startup item (HKCU Run or user Startup folder) with backup.
        /// </summary>
        public bool DisableStartupItem(StartupControlItem item, out string message)
        {
            if (item is null)
            {
                message = "Invalid startup item.";
                return false;
            }

            if (!item.CanDisable)
            {
                message = "This startup item is read-only in this phase.";
                return false;
            }

            try
            {
                if (string.Equals(item.OriginalLocation, "HKCU Run", StringComparison.OrdinalIgnoreCase))
                {
                    return DisableHkcuRunItem(item, out message);
                }

                if (string.Equals(item.OriginalLocation, "User Startup Folder", StringComparison.OrdinalIgnoreCase))
                {
                    return DisableUserStartupItem(item, out message);
                }

                message = "This startup location is not modifiable in this phase.";
                return false;
            }
            catch
            {
                message = "Failed to disable startup item due to an unexpected error.";
                return false;
            }
        }

        /// <summary>
        /// Restore a previously disabled startup item (from WinTweaker backups).
        /// </summary>
        public bool RestoreStartupItem(StartupControlItem item, out string message)
        {
            if (item is null)
            {
                message = "Invalid startup item.";
                return false;
            }

            try
            {
                if (string.Equals(item.OriginalLocation, "HKCU Run", StringComparison.OrdinalIgnoreCase))
                {
                    return RestoreHkcuRunItem(item, out message);
                }

                if (string.Equals(item.OriginalLocation, "User Startup Folder", StringComparison.OrdinalIgnoreCase))
                {
                    return RestoreUserStartupItem(item, out message);
                }

                message = "This startup location is not restorable in this phase.";
                return false;
            }
            catch
            {
                message = "Failed to restore startup item due to an unexpected error.";
                return false;
            }
        }

        #region StartupApproved (Task Manager / Settings state)

        private const string StartupApprovedBasePath =
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

        private const string ApprovedRun = "Run";
        private const string ApprovedRun32 = "Run32";
        private const string ApprovedStartupFolder = "StartupFolder";

        /// <summary>
        /// Reads Explorer's StartupApproved state for one entry. The first byte of the binary value is the state:
        /// 02/06 (even) = enabled, 03/07 (odd) = disabled. Returns null when no state is recorded (= enabled).
        /// </summary>
        private static bool? ReadStartupApprovedDisabled(RegistryHive hive, string subKey, string valueName)
        {
            if (string.IsNullOrEmpty(valueName))
            {
                return null;
            }

            try
            {
                // StartupApproved always lives in the native (64-bit) view; the flag is ignored on 32-bit Windows.
                var view = hive == RegistryHive.LocalMachine ? RegistryView.Registry64 : RegistryView.Default;
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(StartupApprovedBasePath + @"\" + subKey, false);
                if (key?.GetValue(valueName) is byte[] data && data.Length > 0)
                {
                    return (data[0] & 0x01) == 0x01;
                }
            }
            catch
            {
                // Treat unreadable state as "not recorded".
            }

            return null;
        }

        /// <summary>
        /// True when the entry was switched off in Task Manager / Settings. Machine-wide entries can be disabled either
        /// machine-wide (HKLM) or per user (HKCU), so both are checked for them.
        /// </summary>
        private static bool IsDisabledByStartupApproved(string subKey, string valueName, bool machineEntry)
        {
            if (ReadStartupApprovedDisabled(RegistryHive.CurrentUser, subKey, valueName) == true)
            {
                return true;
            }

            return machineEntry && ReadStartupApprovedDisabled(RegistryHive.LocalMachine, subKey, valueName) == true;
        }

        /// <summary>desktop.ini and hidden/system files are not startup programs.</summary>
        private static bool IsIgnorableStartupFile(string file)
        {
            try
            {
                if (string.Equals(Path.GetFileName(file), "desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var attributes = File.GetAttributes(file);
                return (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
            }
            catch
            {
                return true;
            }
        }

        #endregion

        #region Scan helpers

        private static void ScanHkcuRun(List<StartupControlItem> items)
        {
            using var key = Registry.CurrentUser.OpenSubKey(HkcuRunPath, false);
            if (key is null)
            {
                return;
            }

            foreach (var valueName in key.GetValueNames())
            {
                try
                {
                    if (string.IsNullOrEmpty(valueName))
                    {
                        continue; // "(Default)" value is not a startup entry.
                    }

                    var value = key.GetValue(valueName);
                    var command = value?.ToString() ?? string.Empty;

                    var item = CreateBaseItem(
                        id: "HKCU:" + valueName,
                        name: valueName,
                        command: command,
                        source: "HKCU Run",
                        originalLocation: "HKCU Run",
                        isCurrentUser: true,
                        canDisable: true,
                        isEnabled: !IsDisabledByStartupApproved(ApprovedRun, valueName, machineEntry: false));

                    item.RegistryHive = "HKCU";
                    item.RegistryPath = HkcuRunPath;
                    item.RegistryValueName = valueName;
                    item.BackupKey = valueName;

                    items.Add(item);
                }
                catch
                {
                    // Ignore single entry failure.
                }
            }
        }

        private static void ScanHkcuBackup(List<StartupControlItem> items)
        {
            using var backupKey = Registry.CurrentUser.OpenSubKey(BackupRunKeyPath, false);
            if (backupKey is null)
            {
                return;
            }

            // Determine HKCU Run entries that still exist (enabled, or disabled via Task Manager) to avoid duplicates.
            var enabledIds = new HashSet<string>(
                items
                    .Where(i => string.Equals(i.OriginalLocation, "HKCU Run", StringComparison.OrdinalIgnoreCase) && !i.WasDisabledByWinTweaker)
                    .Select(i => i.BackupKey),
                StringComparer.OrdinalIgnoreCase);

            foreach (var valueName in backupKey.GetValueNames())
            {
                try
                {
                    if (enabledIds.Contains(valueName))
                    {
                        continue;
                    }

                    var value = backupKey.GetValue(valueName);
                    var command = value?.ToString() ?? string.Empty;

                    var item = CreateBaseItem(
                        id: "HKCU_BACKUP:" + valueName,
                        name: valueName,
                        command: command,
                        source: "HKCU Run (Backup)",
                        originalLocation: "HKCU Run",
                        isCurrentUser: true,
                        canDisable: true,
                        isEnabled: false);

                    item.RegistryHive = "HKCU";
                    item.RegistryPath = HkcuRunPath;
                    item.RegistryValueName = valueName;
                    item.BackupKey = valueName;
                    item.WasDisabledByWinTweaker = true;

                    items.Add(item);
                }
                catch
                {
                    // Ignore single entry failure.
                }
            }
        }

        private static void ScanHklmRun(List<StartupControlItem> items)
        {
            if (Environment.Is64BitOperatingSystem)
            {
                // Native (64-bit) Run key: state is tracked under StartupApproved\Run.
                ScanHklmRunView(items, RegistryView.Registry64, "HKLM:", HklmRunPath, ApprovedRun);
                // 32-bit (WOW6432Node) Run key: state is tracked under StartupApproved\Run32.
                ScanHklmRunView(items, RegistryView.Registry32, "HKLM32:",
                    @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", ApprovedRun32);
            }
            else
            {
                ScanHklmRunView(items, RegistryView.Default, "HKLM:", HklmRunPath, ApprovedRun);
            }
        }

        private static void ScanHklmRunView(
            List<StartupControlItem> items,
            RegistryView view,
            string idPrefix,
            string displayPath,
            string approvedSubKey)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(HklmRunPath, false);
                if (key is null)
                {
                    return;
                }

                foreach (var valueName in key.GetValueNames())
                {
                    try
                    {
                        if (string.IsNullOrEmpty(valueName))
                        {
                            continue;
                        }

                        var value = key.GetValue(valueName);
                        var command = value?.ToString() ?? string.Empty;

                        var item = CreateBaseItem(
                            id: idPrefix + valueName,
                            name: valueName,
                            command: command,
                            source: "HKLM Run",
                            originalLocation: "HKLM Run",
                            isCurrentUser: false,
                            canDisable: false,
                            isEnabled: !IsDisabledByStartupApproved(approvedSubKey, valueName, machineEntry: true));

                        item.RegistryHive = "HKLM";
                        item.RegistryPath = displayPath;
                        item.RegistryValueName = valueName;

                        items.Add(item);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                // Ignore this view on failure.
            }
        }

        private static void ScanUserStartup(List<StartupControlItem> items)
        {
            if (string.IsNullOrWhiteSpace(UserStartupFolder) || !Directory.Exists(UserStartupFolder))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(UserStartupFolder))
            {
                try
                {
                    if (IsIgnorableStartupFile(file))
                    {
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(file);

                    var item = CreateBaseItem(
                        id: "USER_STARTUP:" + file,
                        name: name,
                        command: file,
                        source: "User Startup Folder",
                        originalLocation: "User Startup Folder",
                        isCurrentUser: true,
                        canDisable: true,
                        isEnabled: !IsDisabledByStartupApproved(ApprovedStartupFolder, Path.GetFileName(file), machineEntry: false));

                    item.FolderPath = UserStartupFolder;
                    item.FilePath = file;
                    item.BackupKey = Path.GetFileName(file);

                    items.Add(item);
                }
                catch
                {
                }
            }
        }

        private static void ScanUserStartupBackup(List<StartupControlItem> items)
        {
            if (!Directory.Exists(UserStartupBackupFolder))
            {
                return;
            }

            var enabledFileNames = new HashSet<string>(
                items
                    .Where(i => string.Equals(i.OriginalLocation, "User Startup Folder", StringComparison.OrdinalIgnoreCase) && !i.WasDisabledByWinTweaker)
                    .Select(i => i.BackupKey),
                StringComparer.OrdinalIgnoreCase);

            foreach (var file in Directory.EnumerateFiles(UserStartupBackupFolder))
            {
                try
                {
                    if (IsIgnorableStartupFile(file))
                    {
                        continue;
                    }

                    var fileName = Path.GetFileName(file);
                    if (enabledFileNames.Contains(fileName))
                    {
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(file);

                    var item = CreateBaseItem(
                        id: "USER_STARTUP_BACKUP:" + file,
                        name: name,
                        command: file,
                        source: "User Startup Folder (Backup)",
                        originalLocation: "User Startup Folder",
                        isCurrentUser: true,
                        canDisable: true,
                        isEnabled: false);

                    item.FolderPath = UserStartupFolder;
                    item.FilePath = Path.Combine(UserStartupFolder, fileName);
                    item.BackupKey = fileName;
                    item.WasDisabledByWinTweaker = true;

                    items.Add(item);
                }
                catch
                {
                }
            }
        }

        private static void ScanCommonStartup(List<StartupControlItem> items)
        {
            if (string.IsNullOrWhiteSpace(CommonStartupFolder) || !Directory.Exists(CommonStartupFolder))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(CommonStartupFolder))
            {
                try
                {
                    if (IsIgnorableStartupFile(file))
                    {
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(file);

                    var item = CreateBaseItem(
                        id: "COMMON_STARTUP:" + file,
                        name: name,
                        command: file,
                        source: "Common Startup Folder",
                        originalLocation: "Common Startup Folder",
                        isCurrentUser: false,
                        canDisable: false,
                        isEnabled: !IsDisabledByStartupApproved(ApprovedStartupFolder, Path.GetFileName(file), machineEntry: true));

                    item.FolderPath = CommonStartupFolder;
                    item.FilePath = file;

                    items.Add(item);
                }
                catch
                {
                }
            }
        }

        private static StartupControlItem CreateBaseItem(
            string id,
            string name,
            string command,
            string source,
            string originalLocation,
            bool isCurrentUser,
            bool canDisable,
            bool isEnabled)
        {
            var item = new StartupControlItem
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? "Unknown" : name,
                CommandOrPath = string.IsNullOrWhiteSpace(command) ? "Unknown" : command,
                Source = source,
                OriginalLocation = originalLocation,
                IsCurrentUser = isCurrentUser,
                CanDisable = canDisable,
                IsEnabled = isEnabled
            };

            ApplyClassification(item);
            return item;
        }

        #endregion

        #region Disable / Restore helpers

        private static bool DisableHkcuRunItem(StartupControlItem item, out string message)
        {
            try
            {
                using var runKey = Registry.CurrentUser.OpenSubKey(HkcuRunPath, writable: true);
                if (runKey is null)
                {
                    message = "HKCU Run key not found.";
                    return false;
                }

                var valueName = item.RegistryValueName ?? item.BackupKey;
                if (string.IsNullOrWhiteSpace(valueName))
                {
                    message = "Registry value name is missing.";
                    return false;
                }

                // Read raw (unexpanded) so REG_EXPAND_SZ values like "%LOCALAPPDATA%\..." survive the round trip.
                var value = runKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value is null)
                {
                    message = "Startup entry is already removed from HKCU Run.";
                    return false;
                }

                var kind = GetStringValueKind(runKey, valueName);

                using var backupKey = Registry.CurrentUser.CreateSubKey(BackupRunKeyPath, writable: true);
                if (backupKey is null)
                {
                    // Never delete the original when the backup could not be written.
                    message = "Failed to disable HKCU Run startup item.";
                    return false;
                }

                backupKey.SetValue(valueName, value.ToString() ?? string.Empty, kind);

                runKey.DeleteValue(valueName, throwOnMissingValue: false);

                message = "Startup item disabled and backed up from HKCU Run.";
                return true;
            }
            catch
            {
                message = "Failed to disable HKCU Run startup item.";
                return false;
            }
        }

        private static bool RestoreHkcuRunItem(StartupControlItem item, out string message)
        {
            try
            {
                using var backupKey = Registry.CurrentUser.OpenSubKey(BackupRunKeyPath, writable: true);
                if (backupKey is null)
                {
                    message = "No backup key found for HKCU Run.";
                    return false;
                }

                var valueName = item.RegistryValueName ?? item.BackupKey;
                if (string.IsNullOrWhiteSpace(valueName))
                {
                    message = "Registry value name is missing.";
                    return false;
                }

                var value = backupKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value is null)
                {
                    message = "No backup value found for this startup item.";
                    return false;
                }

                var kind = GetStringValueKind(backupKey, valueName);

                using var runKey = Registry.CurrentUser.CreateSubKey(HkcuRunPath, writable: true);
                if (runKey is null)
                {
                    // Keep the backup when the Run key could not be opened.
                    message = "Failed to restore HKCU Run startup item.";
                    return false;
                }

                runKey.SetValue(valueName, value.ToString() ?? string.Empty, kind);

                backupKey.DeleteValue(valueName, throwOnMissingValue: false);

                message = "Startup item restored to HKCU Run from backup.";
                return true;
            }
            catch
            {
                message = "Failed to restore HKCU Run startup item.";
                return false;
            }
        }

        /// <summary>REG_EXPAND_SZ stays REG_EXPAND_SZ; everything else is written as REG_SZ.</summary>
        private static RegistryValueKind GetStringValueKind(RegistryKey key, string valueName)
        {
            try
            {
                return key.GetValueKind(valueName) == RegistryValueKind.ExpandString
                    ? RegistryValueKind.ExpandString
                    : RegistryValueKind.String;
            }
            catch
            {
                return RegistryValueKind.String;
            }
        }

        private static bool DisableUserStartupItem(StartupControlItem item, out string message)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(item.FilePath))
                {
                    message = "Startup file path is missing.";
                    return false;
                }

                var originalPath = item.FilePath;
                if (!File.Exists(originalPath))
                {
                    message = "Startup file is already removed from user Startup folder.";
                    return false;
                }

                Directory.CreateDirectory(UserStartupBackupFolder);

                var fileName = Path.GetFileName(originalPath);
                var backupPath = Path.Combine(UserStartupBackupFolder, fileName);

                // Ensure unique backup path if needed.
                backupPath = GetUniqueFilePath(backupPath);

                File.Move(originalPath, backupPath);

                message = "Startup file moved to WinTweaker backup folder.";
                return true;
            }
            catch
            {
                message = "Failed to disable user Startup folder item.";
                return false;
            }
        }

        private static bool RestoreUserStartupItem(StartupControlItem item, out string message)
        {
            try
            {
                var fileName = item.BackupKey;
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    message = "Backup file name is missing.";
                    return false;
                }

                Directory.CreateDirectory(UserStartupFolder);

                var backupPath = Path.Combine(UserStartupBackupFolder, fileName);
                if (!File.Exists(backupPath))
                {
                    message = "Backup file not found for this startup item.";
                    return false;
                }

                var targetPath = Path.Combine(UserStartupFolder, fileName);

                if (File.Exists(targetPath))
                {
                    message = "Startup file already exists in user Startup folder.";
                    return false;
                }

                File.Move(backupPath, targetPath);

                message = "Startup file restored from WinTweaker backup folder.";
                return true;
            }
            catch
            {
                message = "Failed to restore user Startup folder item.";
                return false;
            }
        }

        private static string GetUniqueFilePath(string path)
        {
            if (!File.Exists(path))
            {
                return path;
            }

            var directory = Path.GetDirectoryName(path) ?? string.Empty;
            var fileNameWithoutExt = Path.GetFileNameWithoutExtension(path);
            var extension = Path.GetExtension(path);

            var index = 1;
            while (true)
            {
                var candidate = Path.Combine(directory, $"{fileNameWithoutExt}_{index}{extension}");
                if (!File.Exists(candidate))
                {
                    return candidate;
                }

                index++;
            }
        }

        #endregion

        #region Classification

        private static void ApplyClassification(StartupControlItem item)
        {
            // Classify on the entry name, the executable's file name and its publisher only — never on the whole
            // path (otherwise "amd" matches "C:\ProgramData\..." and "update" matches any folder name).
            var exePath = ExtractExecutablePath(item.CommandOrPath);
            var fileName = SafeFileNameWithoutExtension(exePath);
            var publisher = GetPublisher(exePath);

            var identity = item.Name + " | " + fileName + " | " + publisher;
            var words = ToWordText(identity);
            var raw = identity.ToLowerInvariant();

            StartupItemCategory category = StartupItemCategory.Unknown;
            string recommendation = "Review Carefully";
            string reason = "Details about this startup item are limited. Review it carefully before disabling.";

            // Security / Windows security.
            if (MatchesAny(words, raw,"securityhealth", "defender", "windows security", "antivirus", "avguard", "securitycenter"))
            {
                category = StartupItemCategory.Security;
                recommendation = "Keep Enabled";
                reason = "Related to security or antivirus features. It is usually important for system protection.";
            }
            // Drivers / audio.
            else if (MatchesAny(words, raw,"realtek", "rtk", "audio", "soundblaster"))
            {
                category = StartupItemCategory.Audio;
                recommendation = "Review Carefully";
                reason = "Likely related to audio drivers or utilities. Disabling may affect sound features.";
            }
            else if (MatchesAny(words, raw,"nvidia", "amd", "advanced micro devices", "radeon", "intel graphics", "geforce"))
            {
                category = StartupItemCategory.Driver;
                recommendation = "Review Carefully";
                reason = "Likely related to graphics drivers. Disabling may affect display or GPU tools.";
            }
            else if (MatchesAny(words, raw,"logitech", "corsair", "razer", "steelseries", "mouse", "keyboard"))
            {
                category = StartupItemCategory.Peripheral;
                recommendation = "Review Carefully";
                reason = "Likely related to mouse or keyboard utilities. Disabling may remove extra device features.";
            }
            else if (MatchesAny(words, raw,"rgb", "icue", "synapse", "aura", "mystic light"))
            {
                category = StartupItemCategory.Rgb;
                recommendation = "Optional";
                reason = "Controls lighting or cosmetic features. Disabling usually affects appearance only.";
            }
            // Chat / communication.
            else if (MatchesAny(words, raw,"discord", "telegram", "whatsapp", "skype", "signal", "teamspeak"))
            {
                category = StartupItemCategory.Chat;
                recommendation = "Safe To Disable";
                reason = "Chat or communication app. Not required for Windows to start; you can open it manually.";
            }
            // Game launchers.
            else if (MatchesAny(words, raw,"steam", "epic", "riot", "battle.net", "battlenet", "ea desktop", "origin", "ubisoft", "uplay"))
            {
                category = StartupItemCategory.GameLauncher;
                recommendation = "Safe To Disable";
                reason = "Game launcher. Usually not needed to run automatically with Windows.";
            }
            // Cloud sync.
            else if (MatchesAny(words, raw,"onedrive", "dropbox", "google drive", "googledrive", "icloud"))
            {
                category = StartupItemCategory.CloudSync;
                recommendation = "Optional";
                reason = "Cloud sync client. Disabling from startup may delay sync until you open it manually.";
            }
            // Updaters.
            else if (MatchesAny(words, raw,"updater", "update", "auto-update", "autoupdate"))
            {
                category = StartupItemCategory.Updater;
                recommendation = "Optional";
                reason = "Updater component. Disabling from startup may delay automatic updates.";
            }
            // Productivity / user apps.
            else if (MatchesAny(words, raw,"spotify", "adobe", "teams", "zoom", "notion", "slack", "office", "word", "excel", "outlook"))
            {
                category = StartupItemCategory.Productivity;
                recommendation = "Safe To Disable";
                reason = "User or productivity app. Not required for Windows to start; you can open it when needed.";
            }

            item.Category = category;
            item.Recommendation = recommendation;
            item.Reason = reason;
        }

        /// <summary>
        /// Token matching on the identity text (name | file name | publisher).
        /// Short tokens (4 characters or fewer: "amd", "rtk", "rgb", "epic", ...) must match a whole word, where
        /// camelCase / digit transitions count as word breaks ("RtkAudUService64" contains the word "rtk", but
        /// "ProgramData" does not contain the word "amd"). Longer tokens may also match inside a compound file name
        /// such as "SecurityHealthSystray" or "GoogleUpdate".
        /// </summary>
        private static bool MatchesAny(string words, string raw, params string[] tokens)
        {
            foreach (var token in tokens)
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                var t = token.ToLowerInvariant();

                if (words.Contains(" " + t + " ", StringComparison.Ordinal))
                {
                    return true;
                }

                if (t.Length > 4 && raw.Contains(t, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Lower-cased text where every word is delimited by single spaces (including leading/trailing), splitting on
        /// punctuation, camelCase ("OneDriveSetup" -> "one drive setup"), acronyms ("AMDNoise" -> "amd noise") and
        /// letter/digit transitions.
        /// </summary>
        private static string ToWordText(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length + 16);
            sb.Append(' ');

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (!char.IsLetterOrDigit(c))
                {
                    if (sb[^1] != ' ')
                    {
                        sb.Append(' ');
                    }

                    continue;
                }

                if (i > 0 && char.IsLetterOrDigit(text[i - 1]))
                {
                    var prev = text[i - 1];
                    var boundary =
                        (char.IsLower(prev) && char.IsUpper(c)) ||
                        (char.IsDigit(prev) != char.IsDigit(c)) ||
                        (char.IsUpper(prev) && char.IsUpper(c) && i + 1 < text.Length && char.IsLower(text[i + 1]));

                    if (boundary && sb[^1] != ' ')
                    {
                        sb.Append(' ');
                    }
                }

                sb.Append(char.ToLowerInvariant(c));
            }

            if (sb[^1] != ' ')
            {
                sb.Append(' ');
            }

            return sb.ToString();
        }

        /// <summary>Best-effort extraction of the executable path from a Run command line or a file path.</summary>
        private static string ExtractExecutablePath(string command)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(command))
                {
                    return string.Empty;
                }

                var c = Environment.ExpandEnvironmentVariables(command.Trim());

                if (c.StartsWith('"'))
                {
                    var end = c.IndexOf('"', 1);
                    return end > 1 ? c.Substring(1, end - 1) : c.Trim('"');
                }

                if (File.Exists(c))
                {
                    return c;
                }

                var exeIdx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exeIdx >= 0)
                {
                    return c.Substring(0, exeIdx + 4);
                }

                var space = c.IndexOf(' ');
                return space > 0 ? c.Substring(0, space) : c;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string SafeFileNameWithoutExtension(string path)
        {
            try
            {
                return string.IsNullOrEmpty(path) ? string.Empty : (Path.GetFileNameWithoutExtension(path) ?? string.Empty);
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>Company name from the executable's version resource, or empty when unavailable.</summary>
        private static string GetPublisher(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) ||
                    !Path.IsPathFullyQualified(exePath) ||
                    !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(exePath))
                {
                    return string.Empty;
                }

                return System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath).CompanyName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        #endregion
    }
}

