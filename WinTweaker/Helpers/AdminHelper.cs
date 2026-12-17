using System.Diagnostics;
using System.Security.Principal;

namespace WinTweaker.Helpers
{
    /// <summary>Single source of truth for "is this app running as administrator?".</summary>
    public static class AdminHelper
    {
        private static bool? _isAdmin;

        public static bool IsAdmin
        {
            get
            {
                if (_isAdmin.HasValue)
                    return _isAdmin.Value;
                try
                {
                    using var identity = WindowsIdentity.GetCurrent();
                    _isAdmin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch
                {
                    _isAdmin = false;
                }
                return _isAdmin.Value;
            }
        }

        /// <summary>Starts a new elevated copy of the app (UAC prompt) and closes this one. Returns false if the user declined.</summary>
        public static bool RestartAsAdmin()
        {
            try
            {
                var exe = System.Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe))
                    return false;
                Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true, Verb = "runas" });
                Microsoft.UI.Xaml.Application.Current.Exit();
                return true;
            }
            catch
            {
                return false; // user pressed "No" on the UAC prompt
            }
        }
    }
}
