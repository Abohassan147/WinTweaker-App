using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using WinTweaker.Helpers;
using WinTweaker.Services;

namespace WinTweaker.Tweaks
{
    /// <summary>Saved original value of one registry value, so "off" puts things back exactly as they were.</summary>
    public sealed class SavedValue
    {
        public bool Existed { get; set; }
        /// <summary>False when the registry key itself did not exist; it is removed again on undo if it ends up empty.</summary>
        public bool KeyExisted { get; set; } = true;
        /// <summary>RegistryValueKind as int.</summary>
        public int Kind { get; set; }
        public string? Text { get; set; }
        public long Number { get; set; }
    }

    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(Dictionary<string, List<SavedValue>>))]
    internal partial class TweakStateJsonContext : JsonSerializerContext
    {
    }

    public enum TweakApplyResult
    {
        Ok,
        NeedsAdmin,
        Failed,
        NotSupported,
        /// <summary>Windows itself refuses the change even for an administrator (protected setting).</summary>
        BlockedByWindows
    }

    /// <summary>
    /// Reads and applies tweaks. Every change first remembers the exact previous value
    /// (%LocalAppData%\WinTweaker\tweak-state.json) and switching a tweak off restores it.
    /// </summary>
    public static class TweakEngine
    {
        private static readonly object Sync = new();
        private static Dictionary<string, List<SavedValue>>? _state;

        private static string StatePath => Path.Combine(AppSettingsService.GetAppDataFolder(), "tweak-state.json");

        public static bool IsSupported(TweakDefinition t)
            => !t.Windows11Only || WindowsVersionService.GetWindowsInfo().IsWindows11;

        public static bool CanApply(TweakDefinition t) => !t.NeedsAdmin || AdminHelper.IsAdmin;

        /// <summary>True when the improvement is currently applied on this PC.</summary>
        public static bool IsOn(TweakDefinition t)
        {
            try
            {
                if (t.CustomIsOn != null)
                    return t.CustomIsOn();
                if (t.Ops.Count == 0)
                    return false;
                foreach (var op in t.Ops)
                {
                    if (!ValueEquals(ReadRaw(op), op.OnValue))
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static TweakApplyResult Apply(TweakDefinition t, bool on)
        {
            if (!IsSupported(t))
                return TweakApplyResult.NotSupported;
            if (!CanApply(t))
                return TweakApplyResult.NeedsAdmin;

            try
            {
                if (t.NeedsAdmin)
                    RestorePointGateService.RequireRestorePointBeforeTweak(t.Id);

                // Registry values first (they are snapshotted), then the custom part if the tweak has one.
                var ok = true;
                if (t.Ops.Count > 0)
                    ok = on ? TurnOn(t) : TurnOff(t);
                if (t.CustomApply != null)
                    ok = t.CustomApply(on) && IsOn(t) == on;

                if (!_batch)
                    Native.BroadcastSettingChange();
                TweakLogService.Log("Tweaks", on ? "On" : "Off", t.Id, ok);
                return ok ? TweakApplyResult.Ok : TweakApplyResult.Failed;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Put back whatever was already written so a half-applied change never stays behind.
                if (on) Rollback(t);
                var blocked = AdminHelper.IsAdmin;
                TweakLogService.Log("Tweaks", on ? "On" : "Off", t.Id, false, blocked ? "Blocked by Windows" : "Access denied");
                return blocked ? TweakApplyResult.BlockedByWindows : TweakApplyResult.NeedsAdmin;
            }
            catch (Exception ex)
            {
                if (on) Rollback(t);
                TweakLogService.Log("Tweaks", on ? "On" : "Off", t.Id, false, ex.Message);
                return TweakApplyResult.Failed;
            }
        }

        private static volatile bool _batch;

        /// <summary>
        /// Applies several tweaks in one go and tells Windows about the change only once at the end
        /// (telling it after every single one costs over a second each). Returns the ids that succeeded.
        /// </summary>
        public static List<string> ApplyMany(IEnumerable<TweakDefinition> tweaks, bool on)
        {
            var done = new List<string>();
            _batch = true;
            try
            {
                foreach (var t in tweaks)
                {
                    if (Apply(t, on) == TweakApplyResult.Ok)
                        done.Add(t.Id);
                }
            }
            finally
            {
                _batch = false;
                Native.BroadcastSettingChange();
            }
            return done;
        }

        /// <summary>Best-effort undo after a failed "on": restores the snapshot and forgets it.</summary>
        private static void Rollback(TweakDefinition t)
        {
            try
            {
                if (t.Ops.Count > 0)
                    TurnOff(t);
            }
            catch
            {
                lock (Sync)
                {
                    if (LoadState().Remove(t.Id))
                        SaveState();
                }
            }
        }

        private static bool TurnOn(TweakDefinition t)
        {
            // Remember the original values once (do not overwrite an existing snapshot).
            lock (Sync)
            {
                var state = LoadState();
                if (!state.ContainsKey(t.Id))
                {
                    state[t.Id] = t.Ops.Select(Snapshot).ToList();
                    SaveState();
                }
            }

            foreach (var op in t.Ops)
                WriteRaw(op, op.OnValue);
            return t.CustomIsOn != null || IsOn(t);
        }

        private static bool TurnOff(TweakDefinition t)
        {
            List<SavedValue>? saved = null;
            lock (Sync)
            {
                LoadState().TryGetValue(t.Id, out saved);
            }

            for (var i = 0; i < t.Ops.Count; i++)
            {
                var op = t.Ops[i];
                var original = saved != null && i < saved.Count ? saved[i] : null;

                // A snapshot exists only when this app switched the tweak on: then every value goes back exactly
                // as it was. Without a snapshot the tweak was already on before, so use the normal Windows value.
                try
                {
                    if (original != null)
                    {
                        WriteSaved(op, original);
                        if (!original.KeyExisted)
                            RemoveKeyIfEmpty(op);
                    }
                    else
                    {
                        WriteRaw(op, op.OffValue);
                    }
                }
                catch (UnauthorizedAccessException) when (original is { Existed: false })
                {
                    // The value could never be written in the first place; just tidy the key we created.
                    RemoveKeyIfEmpty(op);
                }
            }

            lock (Sync)
            {
                if (LoadState().Remove(t.Id))
                    SaveState();
            }
            return t.CustomIsOn != null || !IsOn(t);
        }

        private static void RemoveKeyIfEmpty(RegOp op)
        {
            try
            {
                using var root = BaseKey(op.Hive);
                using (var key = root.OpenSubKey(op.Path, false))
                {
                    if (key == null || key.ValueCount > 0 || key.SubKeyCount > 0)
                        return;
                }
                root.DeleteSubKey(op.Path, false);
            }
            catch
            {
                // An empty key left behind is harmless.
            }
        }

        // ---------- registry helpers ----------

        private static RegistryKey BaseKey(RegHive hive)
            => RegistryKey.OpenBaseKey(hive == RegHive.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);

        private static object? ReadRaw(RegOp op)
        {
            using var root = BaseKey(op.Hive);
            using var key = root.OpenSubKey(op.Path, false);
            return key?.GetValue(op.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        private static SavedValue Snapshot(RegOp op)
        {
            using var root = BaseKey(op.Hive);
            using var key = root.OpenSubKey(op.Path, false);
            var value = key?.GetValue(op.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (key == null || value == null)
                return new SavedValue { Existed = false, KeyExisted = key != null };

            var kind = key.GetValueKind(op.Name);
            var saved = new SavedValue { Existed = true, Kind = (int)kind };
            switch (value)
            {
                case int i: saved.Number = i; break;
                case long l: saved.Number = l; break;
                case string s: saved.Text = s; break;
                case byte[] b: saved.Text = Convert.ToBase64String(b); break;
                case string[] arr: saved.Text = string.Join("\n", arr); break;
                default: saved.Text = value.ToString(); break;
            }
            return saved;
        }

        private static object? FromSaved(SavedValue s)
        {
            if (!s.Existed) return null;
            return (RegistryValueKind)s.Kind switch
            {
                RegistryValueKind.DWord => (int)s.Number,
                RegistryValueKind.QWord => s.Number,
                RegistryValueKind.Binary => Convert.FromBase64String(s.Text ?? string.Empty),
                RegistryValueKind.MultiString => (s.Text ?? string.Empty).Split('\n'),
                _ => s.Text ?? string.Empty
            };
        }

        private static void WriteSaved(RegOp op, SavedValue s)
        {
            if (!s.Existed)
            {
                DeleteValue(op);
                return;
            }
            using var root = BaseKey(op.Hive);
            using var key = root.CreateSubKey(op.Path, true);
            key.SetValue(op.Name, FromSaved(s)!, (RegistryValueKind)s.Kind);
        }

        private static void WriteRaw(RegOp op, object? value)
        {
            if (value == null)
            {
                DeleteValue(op);
                return;
            }
            using var root = BaseKey(op.Hive);
            using var key = root.CreateSubKey(op.Path, true);
            if (value is int i)
                key.SetValue(op.Name, i, RegistryValueKind.DWord);
            else
                key.SetValue(op.Name, value.ToString() ?? string.Empty, RegistryValueKind.String);
        }

        private static void DeleteValue(RegOp op)
        {
            using var root = BaseKey(op.Hive);
            using var key = root.OpenSubKey(op.Path, true);
            key?.DeleteValue(op.Name, false);
        }

        private static bool ValueEquals(object? actual, object? expected)
        {
            if (expected == null) return actual == null;
            if (actual == null) return false;
            if (expected is int e)
            {
                return actual switch
                {
                    int a => a == e,
                    long l => l == e,
                    string s => int.TryParse(s, out var p) && p == e,
                    _ => false
                };
            }
            return string.Equals(actual.ToString(), expected.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // ---------- state file ----------

        private static Dictionary<string, List<SavedValue>> LoadState()
        {
            if (_state != null) return _state;
            try
            {
                if (File.Exists(StatePath))
                {
                    var json = File.ReadAllText(StatePath);
                    _state = JsonSerializer.Deserialize(json, TweakStateJsonContext.Default.DictionaryStringListSavedValue);
                }
            }
            catch
            {
                // Corrupt file: start clean (worst case "off" uses the Windows default value).
            }
            return _state ??= new Dictionary<string, List<SavedValue>>();
        }

        private static void SaveState()
        {
            try
            {
                Directory.CreateDirectory(AppSettingsService.GetAppDataFolder());
                var json = JsonSerializer.Serialize(_state ?? new(), TweakStateJsonContext.Default.DictionaryStringListSavedValue);
                File.WriteAllText(StatePath, json);
            }
            catch
            {
                // Best effort.
            }
        }

        /// <summary>Restarts File Explorer (taskbar + folder windows) so pending changes show up. Blocking: call from a worker thread.</summary>
        public static void RestartExplorer()
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("explorer"))
                {
                    try { p.Kill(); p.WaitForExit(4000); } catch { }
                    finally { p.Dispose(); }
                }
                // Windows normally restarts the shell by itself; only start it if it did not come back.
                System.Threading.Thread.Sleep(2500);
                if (System.Diagnostics.Process.GetProcessesByName("explorer").Length == 0)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true });
            }
            catch
            {
                // Best effort.
            }
        }

        internal static class Native
        {
            private const int HWND_BROADCAST = 0xffff;
            private const uint WM_SETTINGCHANGE = 0x001A;
            private const uint SMTO_ABORTIFHUNG = 0x0002;

            [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string? lParam, uint flags, uint timeout, out UIntPtr result);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SystemParametersInfo(uint action, uint param, ref int vparam, uint winIni);

            [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfo")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SystemParametersInfoSet(uint action, uint param, IntPtr vparam, uint winIni);

            [DllImport("shell32.dll")]
            private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

            internal static void BroadcastSettingChange()
            {
                try
                {
                    SendMessageTimeout((IntPtr)HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 300, out _);
                    SendMessageTimeout((IntPtr)HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "Environment", SMTO_ABORTIFHUNG, 300, out _);
                    SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
                }
                catch
                {
                    // Best effort.
                }
            }
        }
    }
}
