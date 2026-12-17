using System;
using System.Threading.Tasks;

namespace WinTweaker.Services
{
    /// <summary>
    /// Stores the last tweak action and a revert delegate. Global "Undo last change" invokes it.
    /// </summary>
    public static class UndoService
    {
        private static string? _lastSource;
        private static string? _lastActionName;
        private static Func<Task>? _revert;

        /// <summary>Record an undo: source page, action name, and a delegate that reverts the change.</summary>
        public static void RecordUndo(string source, string actionName, Func<Task> revert)
        {
            _lastSource = source;
            _lastActionName = actionName;
            _revert = revert ?? throw new ArgumentNullException(nameof(revert));
        }

        /// <summary>Get the last recorded undo info, or null if none.</summary>
        public static (string Source, string ActionName)? GetLastUndoInfo()
        {
            if (_lastSource == null || _lastActionName == null || _revert == null)
                return null;
            return (_lastSource, _lastActionName);
        }

        /// <summary>Returns true if there is a recorded undo.</summary>
        public static bool HasUndo => _revert != null;

        /// <summary>Run the revert delegate and clear it. Returns true if undo was performed.</summary>
        public static async Task<bool> UndoLastAsync()
        {
            var revert = _revert;
            if (revert == null)
                return false;
            _lastSource = null;
            _lastActionName = null;
            _revert = null;
            try
            {
                await revert().ConfigureAwait(true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Clear any stored undo without running it.</summary>
        public static void ClearUndo()
        {
            _lastSource = null;
            _lastActionName = null;
            _revert = null;
        }
    }
}
