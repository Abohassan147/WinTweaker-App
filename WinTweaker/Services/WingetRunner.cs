using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WinTweaker.Services
{
    /// <summary>
    /// Runs winget.exe directly (no PowerShell, no command-string concatenation) with UTF-8 output decoding.
    /// Used for install/upgrade/list.
    /// </summary>
    public static class WingetRunner
    {
        /// <summary>winget: operation succeeded.</summary>
        public const int ExitOk = 0;
        /// <summary>winget APPINSTALLER_CLI_ERROR_UPDATE_NOT_APPLICABLE (0x8A15002B): no applicable upgrade.</summary>
        public const int ExitNoApplicableUpgrade = unchecked((int)0x8A15002B);
        /// <summary>winget APPINSTALLER_CLI_ERROR_PACKAGE_ALREADY_INSTALLED (0x8A150061).</summary>
        public const int ExitPackageAlreadyInstalled = unchecked((int)0x8A150061);
        /// <summary>winget APPINSTALLER_CLI_ERROR_NO_APPLICATIONS_FOUND (0x8A150014): no package matched.</summary>
        public const int ExitNoApplicationsFound = unchecked((int)0x8A150014);

        /// <summary>Upper bound for a single winget invocation (installs can be slow, but never unbounded).</summary>
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Runs winget with the given argument string. The string is split into individual arguments
        /// (whitespace-separated; single or double quotes group a value) and passed via ArgumentList.
        /// </summary>
        /// <param name="wingetArguments">Arguments after "winget", e.g. "install --id Package.Id -e --source winget".</param>
        /// <param name="progress">Optional; receives each line of stdout/stderr (UTF-8 decoded).</param>
        /// <param name="cancellationToken">Optional cancellation token. The winget process tree is killed on cancellation.</param>
        /// <returns>Exit code and full combined output. Exit code is -1 when winget could not be started or timed out.</returns>
        public static Task<(int ExitCode, string Output)> RunAsync(
            string wingetArguments,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default)
        {
            return RunAsync(SplitArguments(wingetArguments), progress, cancellationToken);
        }

        /// <summary>
        /// Runs winget with an explicit argument list (each item is passed verbatim as one argument; no quoting needed).
        /// </summary>
        public static async Task<(int ExitCode, string Output)> RunAsync(
            IEnumerable<string> wingetArguments,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var psi = new ProcessStartInfo
            {
                FileName = ResolveWingetPath(),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var arg in wingetArguments)
            {
                if (!string.IsNullOrEmpty(arg))
                    psi.ArgumentList.Add(arg);
            }

            // stdout and stderr are pumped on different threads: serialise access to the combined buffer.
            var combined = new StringBuilder();
            var gate = new object();

            void OnLine(string raw)
            {
                var line = NormalizeLineForProgress(raw);
                lock (gate)
                {
                    combined.AppendLine(line);
                }
                progress?.Report(line);
            }

            var result = await ProcessRunner.RunAsync(psi, DefaultTimeout, null, OnLine, cancellationToken).ConfigureAwait(false);

            if (result.Canceled)
                throw new OperationCanceledException(cancellationToken);

            string output;
            lock (gate)
            {
                output = combined.ToString();
            }

            if (!result.Started)
                return (-1, string.IsNullOrEmpty(result.StdErr) ? output : output + result.StdErr);
            if (result.TimedOut)
                return (-1, output);

            return (result.ExitCode, output);
        }

        /// <summary>True when the exit code means "installed / nothing to do" rather than a real failure.</summary>
        public static bool IsSuccessOrAlreadyInstalled(int exitCode)
        {
            return exitCode == ExitOk ||
                   exitCode == ExitNoApplicableUpgrade ||
                   exitCode == ExitPackageAlreadyInstalled;
        }

        private static string ResolveWingetPath()
        {
            try
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "winget.exe");
                    if (File.Exists(alias))
                        return alias;
                }
            }
            catch
            {
                // Fall back to PATH lookup.
            }
            return "winget.exe";
        }

        /// <summary>
        /// Splits a command-line style string into arguments. Whitespace separates arguments; a value wrapped in
        /// single or double quotes is kept as one argument (quotes removed).
        /// </summary>
        internal static List<string> SplitArguments(string? commandLine)
        {
            var args = new List<string>();
            if (string.IsNullOrWhiteSpace(commandLine))
                return args;

            var current = new StringBuilder();
            var inToken = false;
            char quote = '\0';

            foreach (var c in commandLine)
            {
                if (quote != '\0')
                {
                    if (c == quote)
                        quote = '\0';
                    else
                        current.Append(c);
                    continue;
                }

                if ((c == '"' || c == '\'') && !inToken)
                {
                    quote = c;
                    inToken = true;
                    continue;
                }

                if (c == '"')
                {
                    quote = c;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    if (inToken)
                    {
                        args.Add(current.ToString());
                        current.Clear();
                        inToken = false;
                    }
                    continue;
                }

                current.Append(c);
                inToken = true;
            }

            if (inToken)
                args.Add(current.ToString());

            return args;
        }

        /// <summary>
        /// Handle \r (carriage return) so progress shows one updated line instead of duplicating.
        /// Takes the last segment after \r.
        /// </summary>
        private static string NormalizeLineForProgress(string data)
        {
            if (string.IsNullOrEmpty(data)) return data;
            var idx = data.LastIndexOf('\r');
            if (idx >= 0 && idx < data.Length - 1)
                return data[(idx + 1)..].TrimStart();
            return data.TrimEnd('\r');
        }
    }

    /// <summary>Outcome of <see cref="ProcessRunner"/>. <see cref="ExitCode"/> is only meaningful when the process ran to completion.</summary>
    internal readonly record struct ProcessRunResult(
        bool Started,
        bool TimedOut,
        bool Canceled,
        int ExitCode,
        string StdOut,
        string StdErr)
    {
        /// <summary>Process started, finished on its own, and returned 0.</summary>
        public bool Success => Started && !TimedOut && !Canceled && ExitCode == 0;
    }

    /// <summary>
    /// Shared helper for running console child processes: stdout and stderr are drained concurrently (no pipe deadlock),
    /// a real timeout is enforced, the whole process tree is killed on timeout/cancel, and ExitCode is never read from a
    /// process that is still running. Never throws.
    /// </summary>
    internal static class ProcessRunner
    {
        private static readonly TimeSpan DrainGrace = TimeSpan.FromSeconds(5);

        [DllImport("kernel32.dll")]
        private static extern uint GetOEMCP();

        private static Encoding? _oemEncoding;

        /// <summary>Encoding used by legacy console tools (powercfg etc.) when their output is redirected.</summary>
        public static Encoding GetOemEncoding()
        {
            var cached = _oemEncoding;
            if (cached != null)
                return cached;

            Encoding encoding;
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                encoding = Encoding.GetEncoding((int)GetOEMCP());
            }
            catch
            {
                try
                {
                    encoding = Console.OutputEncoding;
                }
                catch
                {
                    encoding = Encoding.UTF8;
                }
            }

            _oemEncoding = encoding;
            return encoding;
        }

        /// <summary>Full path to Windows PowerShell 5.1 (avoids PATH lookups); falls back to "powershell.exe".</summary>
        public static string GetWindowsPowerShellPath()
        {
            try
            {
                var path = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                if (File.Exists(path))
                    return path;
            }
            catch
            {
                // Fall through.
            }
            return "powershell.exe";
        }

        /// <summary>Synchronous wrapper; safe to call from a UI thread (the work runs on the thread pool).</summary>
        public static ProcessRunResult Run(
            ProcessStartInfo startInfo,
            TimeSpan timeout,
            string? standardInput = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return Task.Run(() => RunAsync(startInfo, timeout, standardInput, null, cancellationToken))
                    .GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                return new ProcessRunResult(false, false, false, -1, string.Empty, ex.Message);
            }
        }

        /// <summary>
        /// Starts the process described by <paramref name="startInfo"/> (redirect flags are forced), feeds optional stdin,
        /// and waits for exit, timeout or cancellation.
        /// </summary>
        /// <param name="onLine">Optional callback for every stdout/stderr line. May be invoked from two threads concurrently.</param>
        public static async Task<ProcessRunResult> RunAsync(
            ProcessStartInfo startInfo,
            TimeSpan timeout,
            string? standardInput = null,
            Action<string>? onLine = null,
            CancellationToken cancellationToken = default)
        {
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            startInfo.UseShellExecute = false;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.RedirectStandardInput = standardInput != null;
            startInfo.CreateNoWindow = true;

            using var process = new Process { StartInfo = startInfo };

            try
            {
                if (!process.Start())
                    return new ProcessRunResult(false, false, false, -1, string.Empty, string.Empty);
            }
            catch (Exception ex)
            {
                return new ProcessRunResult(false, false, false, -1, string.Empty, ex.Message);
            }

            var timedOut = false;
            var canceled = false;
            var exitCode = -1;

            try
            {
                // Drain both pipes concurrently so a full stderr buffer can never block the child.
                var outTask = PumpAsync(process.StandardOutput, stdout, onLine);
                var errTask = PumpAsync(process.StandardError, stderr, onLine);

                if (standardInput != null)
                {
                    try
                    {
                        await process.StandardInput.WriteAsync(standardInput).ConfigureAwait(false);
                        process.StandardInput.Close();
                    }
                    catch
                    {
                        // Child exited or closed stdin early.
                    }
                }

                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
                        cts.CancelAfter(timeout);

                    try
                    {
                        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        canceled = cancellationToken.IsCancellationRequested;
                        timedOut = !canceled;

                        try
                        {
                            process.Kill(entireProcessTree: true);
                        }
                        catch
                        {
                            // Already gone or access denied.
                        }

                        try
                        {
                            using var killWait = new CancellationTokenSource(DrainGrace);
                            await process.WaitForExitAsync(killWait.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Best effort.
                        }
                    }
                }

                // Give the pumps a bounded time to reach EOF (a detached grandchild may keep the pipe open forever).
                var pumps = Task.WhenAll(outTask, errTask);
                await Task.WhenAny(pumps, Task.Delay(DrainGrace)).ConfigureAwait(false);

                if (!timedOut && !canceled)
                {
                    try
                    {
                        if (process.HasExited)
                            exitCode = process.ExitCode;
                    }
                    catch
                    {
                        exitCode = -1;
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore.
                }

                lock (stderr)
                {
                    stderr.AppendLine(ex.Message);
                }
            }

            string outText;
            string errText;
            lock (stdout)
            {
                outText = stdout.ToString();
            }
            lock (stderr)
            {
                errText = stderr.ToString();
            }

            return new ProcessRunResult(true, timedOut, canceled, exitCode, outText, errText);
        }

        private static async Task PumpAsync(StreamReader reader, StringBuilder sink, Action<string>? onLine)
        {
            try
            {
                while (true)
                {
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                        break;

                    lock (sink)
                    {
                        sink.AppendLine(line);
                    }

                    if (onLine != null)
                    {
                        try
                        {
                            onLine(line);
                        }
                        catch
                        {
                            // A faulty progress handler must not stop the pump.
                        }
                    }
                }
            }
            catch
            {
                // Pipe closed / process disposed.
            }
        }
    }
}
