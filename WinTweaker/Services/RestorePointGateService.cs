using System;
using System.Management;
using WinTweaker.Helpers;

namespace WinTweaker.Services
{
    public enum RestorePointStatus
    {
        /// <summary>Nothing attempted yet in this session.</summary>
        NotTried,
        /// <summary>A new restore point was created.</summary>
        Created,
        /// <summary>Windows already has a restore point from the last 24 hours and reused it.</summary>
        RecentExists,
        /// <summary>The app is not running as administrator, so no restore point can be made.</summary>
        NotAdmin,
        /// <summary>System Restore is switched off or the request failed.</summary>
        Unavailable
    }

    /// <summary>
    /// Safety net before system-level changes: tries to create ONE Windows restore point per app session.
    /// It never blocks a change (every tweak also remembers its own previous value) and never switches
    /// System Restore on behind the user's back; the outcome is reported honestly through <see cref="Status"/>.
    /// </summary>
    public static class RestorePointGateService
    {
        private static readonly object Sync = new();

        public static RestorePointStatus Status { get; private set; } = RestorePointStatus.NotTried;

        /// <summary>
        /// Call before a system-level or destructive action. Cheap after the first call in a session.
        /// With <paramref name="force"/> a new attempt is always made and a failure is returned as (false, message)
        /// (used by the "create restore point now" button). Without it the result is always success.
        /// </summary>
        public static (bool Success, string? ErrorMessage) RequireRestorePointBeforeTweak(string actionName, bool force = false)
        {
            lock (Sync)
            {
                if (!force && Status != RestorePointStatus.NotTried)
                    return (true, null);

                if (!AdminHelper.IsAdmin)
                {
                    Status = RestorePointStatus.NotAdmin;
                    return force
                        ? (false, LocalizationService.Instance["RP_NeedsAdmin"])
                        : (true, null);
                }

                var before = GetLatestSequenceNumber();
                var description = "WinTweaker - " + (string.IsNullOrWhiteSpace(actionName) ? "changes" : actionName);
                var created = CreateRestorePoint(description, out var error);
                // Windows lists the new restore point a moment after the call returns, so look a few times.
                var after = GetLatestSequenceNumber();
                for (var i = 0; created && i < 10 && !(after.HasValue && (!before.HasValue || after.Value > before.Value)); i++)
                {
                    System.Threading.Thread.Sleep(500);
                    after = GetLatestSequenceNumber();
                }

                if (created && after.HasValue && (!before.HasValue || after.Value > before.Value))
                {
                    Status = RestorePointStatus.Created;
                    TweakLogService.Log("RestorePoint", "Created", $"{description} (#{after})", true);
                    return (true, null);
                }

                if (created && after.HasValue)
                {
                    // Windows skips creating a second restore point within 24 hours but still reports success.
                    Status = RestorePointStatus.RecentExists;
                    TweakLogService.Log("RestorePoint", "RecentExists", $"#{after}", true);
                    return (true, null);
                }

                Status = RestorePointStatus.Unavailable;
                TweakLogService.Log("RestorePoint", "Unavailable", description, false, error);
                return force
                    ? (false, LocalizationService.Instance["RP_Unavailable"])
                    : (true, null);
            }
        }

        private static bool CreateRestorePoint(string description, out string? error)
        {
            error = null;
            try
            {
                var scope = new ManagementScope(@"root\default");
                scope.Connect();
                using var restoreClass = new ManagementClass(scope, new ManagementPath("SystemRestore"), null);
                using var inParams = restoreClass.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = description;
                inParams["RestorePointType"] = 12u; // MODIFY_SETTINGS
                inParams["EventType"] = 100u;       // BEGIN_SYSTEM_CHANGE
                using var outParams = restoreClass.InvokeMethod("CreateRestorePoint", inParams, null);
                var ret = outParams?["ReturnValue"] != null ? Convert.ToUInt32(outParams["ReturnValue"]) : 999u;
                if (ret == 0)
                    return true;
                error = "CreateRestorePoint returned " + ret;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static uint? GetLatestSequenceNumber()
        {
            try
            {
                uint? max = null;
                using var searcher = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber FROM SystemRestore");
                using var results = searcher.Get();
                foreach (ManagementObject obj in results)
                {
                    using (obj)
                    {
                        var seq = Convert.ToUInt32(obj["SequenceNumber"]);
                        if (!max.HasValue || seq > max.Value)
                            max = seq;
                    }
                }
                return max;
            }
            catch
            {
                return null;
            }
        }
    }
}
