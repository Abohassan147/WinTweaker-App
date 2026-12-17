using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    /// <summary>
    /// Incremental drill-down storage analyzer. Lists direct children only; folder sizes
    /// are calculated in background with concurrency limit and optional cache.
    /// Skips reparse points (symlinks/junctions) to avoid loops.
    /// </summary>
    public sealed class StorageAnalyzerService
    {
        private const int ConcurrencyLimit = 5;
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
        private readonly SemaphoreSlim _sizeCalculationSemaphore = new(ConcurrencyLimit, ConcurrencyLimit);
        private readonly Dictionary<string, (long Size, DateTime CachedAt)> _sizeCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _cacheLock = new();

        /// <summary>
        /// UI dispatcher used to marshal <see cref="StorageEntry"/> property changes. Captured automatically when the
        /// service is created on a UI thread; can be set explicitly, or overridden per call.
        /// </summary>
        public DispatcherQueue? Dispatcher { get; set; }

        public StorageAnalyzerService()
        {
            try
            {
                Dispatcher = DispatcherQueue.GetForCurrentThread();
            }
            catch
            {
                Dispatcher = null;
            }
        }

        private static readonly string[] ProtectedFolderNames = new[]
        {
            "Windows",
            "Program Files",
            "Program Files (x86)",
            "ProgramData"
        };

        /// <summary>Returns fixed, ready drives (e.g. C:\, D:\).</summary>
        public IReadOnlyList<(string Name, string RootPath)> GetFixedDrives()
        {
            var list = new List<(string, string)>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                            continue;
                        var name = drive.Name.TrimEnd('\\');
                        list.Add((name, drive.Name));
                    }
                    catch
                    {
                        // Skip inaccessible drive
                    }
                }
            }
            catch
            {
                // Ignore
            }
            return list;
        }

        /// <summary>
        /// Gets direct children (files and folders) of the given path.
        /// Does not perform full recursive size calculation; folder sizes are left for background calculation.
        /// Skips reparse points. Respects IncludeHiddenAndSystem and SkipProtectedFolders.
        /// </summary>
        public IReadOnlyList<StorageEntry> GetDirectChildren(string path, StorageAnalyzerOptions options, CancellationToken cancellationToken = default)
        {
            var entries = new List<StorageEntry>();
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return entries;

            var enumOpts = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false,
                // Reparse points (junctions/symlinks) are always skipped: they cause loops and double counting.
                AttributesToSkip = FileAttributes.ReparsePoint |
                                   (options.IncludeHiddenAndSystem ? FileAttributes.None : (FileAttributes.Hidden | FileAttributes.System))
            };

            try
            {
                // Folders first
                foreach (var dir in Directory.EnumerateDirectories(path, "*", enumOpts))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new DirectoryInfo(dir);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        var name = info.Name;
                        if (options.SkipProtectedFolders && IsProtectedFolder(dir))
                            continue;
                        var entry = new StorageEntry
                        {
                            Name = name,
                            FullPath = dir,
                            IsFolder = true,
                            LastModified = GetLastWriteTimeSafe(info),
                            SizeBytes = -1,
                            SizeDisplay = string.Empty,
                            IsCalculating = true
                        };
                        entries.Add(entry);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        var entry = new StorageEntry
                        {
                            Name = new DirectoryInfo(dir).Name,
                            FullPath = dir,
                            IsFolder = true,
                            AccessDenied = true,
                            SizeDisplay = string.Empty
                        };
                        entries.Add(entry);
                    }
                }

                // Then files
                foreach (var file in Directory.EnumerateFiles(path, "*", enumOpts))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(file);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        var entry = new StorageEntry
                        {
                            Name = info.Name,
                            FullPath = file,
                            IsFolder = false,
                            SizeBytes = info.Length,
                            LastModified = GetLastWriteTimeSafe(info),
                            ItemCount = 1
                        };
                        entries.Add(entry);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        var entry = new StorageEntry
                        {
                            Name = Path.GetFileName(file),
                            FullPath = file,
                            IsFolder = false,
                            AccessDenied = true
                        };
                        entries.Add(entry);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return entries;
            }

            return entries;
        }

        /// <summary>
        /// Calculates folder size in background. Uses semaphore to limit concurrency.
        /// Skips reparse points. Updates the given entry's SizeBytes/SizeDisplay/IsCalculating on the thread pool.
        /// </summary>
        public async Task CalculateFolderSizeAsync(
            StorageEntry entry,
            StorageAnalyzerOptions options,
            CancellationToken cancellationToken = default,
            DispatcherQueue? dispatcher = null)
        {
            if (entry == null || !entry.IsFolder || string.IsNullOrEmpty(entry.FullPath))
                return;

            // StorageEntry raises PropertyChanged and is bound in a ListView, so its properties must only be
            // changed on the UI thread. All updates below are marshalled through this dispatcher when there is one.
            var ui = dispatcher ?? Dispatcher;

            long size = GetCachedSize(entry.FullPath);
            if (size >= 0)
            {
                var cachedSize = size;
                await UpdateEntryAsync(entry, ui, e =>
                {
                    e.SizeBytes = cachedSize;
                    e.IsCalculating = false;
                }).ConfigureAwait(false);
                return;
            }

            await _sizeCalculationSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                size = GetCachedSize(entry.FullPath);
                if (size < 0)
                {
                    size = await ComputeFolderSizeAsync(entry.FullPath, options, cancellationToken).ConfigureAwait(false);
                    SetCachedSize(entry.FullPath, size);
                }

                var finalSize = size;
                await UpdateEntryAsync(entry, ui, e =>
                {
                    e.SizeBytes = finalSize;
                    e.IsCalculating = false;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await UpdateEntryAsync(entry, ui, e => e.IsCalculating = false).ConfigureAwait(false);
                throw;
            }
            catch
            {
                await UpdateEntryAsync(entry, ui, e =>
                {
                    e.AccessDenied = true;
                    e.IsCalculating = false;
                }).ConfigureAwait(false);
            }
            finally
            {
                _sizeCalculationSemaphore.Release();
            }
        }

        /// <summary>
        /// Applies <paramref name="update"/> to the entry on the UI thread when a dispatcher is available (directly when
        /// already on it, or when there is no dispatcher). Completes after the update has run. Never throws.
        /// </summary>
        private static async Task UpdateEntryAsync(StorageEntry entry, DispatcherQueue? dispatcher, Action<StorageEntry> update)
        {
            try
            {
                if (dispatcher == null || dispatcher.HasThreadAccess)
                {
                    update(entry);
                    return;
                }

                var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var queued = dispatcher.TryEnqueue(() =>
                {
                    try
                    {
                        update(entry);
                    }
                    catch
                    {
                        // A binding/handler failure must not take down the UI thread.
                    }
                    finally
                    {
                        done.TrySetResult(true);
                    }
                });

                if (!queued)
                {
                    // Dispatcher is shutting down: the page is gone, nothing left to update.
                    return;
                }

                // Bounded wait so a dispatcher that stops pumping can never hang the size calculation.
                await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
            }
            catch
            {
                // Never rethrow from the update path.
            }
        }

        /// <summary>Scans root of the given drive and returns direct children (e.g. top-level folders and files).</summary>
        public IReadOnlyList<StorageEntry> GetDriveRootChildren(string rootPath, StorageAnalyzerOptions options, CancellationToken cancellationToken = default)
        {
            return GetDirectChildren(rootPath, options, cancellationToken);
        }

        private async Task<long> ComputeFolderSizeAsync(string path, StorageAnalyzerOptions options, CancellationToken cancellationToken)
        {
            long total = 0;
            var enumOpts = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false,
                RecurseSubdirectories = true,
                // Without ReparsePoint here the recursion would descend into junctions (e.g. "Application Data" loops,
                // or links to other volumes) and count their content again.
                AttributesToSkip = FileAttributes.ReparsePoint |
                                   (options.IncludeHiddenAndSystem ? FileAttributes.None : (FileAttributes.Hidden | FileAttributes.System))
            };

            await Task.Run(() =>
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*", enumOpts))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var info = new FileInfo(file);
                            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                                continue;
                            total += info.Length;
                        }
                        catch
                        {
                            // Skip inaccessible
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Return what we have
                }
            }, cancellationToken).ConfigureAwait(false);

            return total;
        }

        private bool IsProtectedFolder(string fullPath)
        {
            var normalized = fullPath.TrimEnd('\\');
            foreach (var name in ProtectedFolderNames)
            {
                if (normalized.EndsWith(name, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (normalized.Contains(Path.DirectorySeparatorChar + name + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static DateTime? GetLastWriteTimeSafe(FileSystemInfo info)
        {
            try
            {
                return info.LastWriteTimeUtc;
            }
            catch
            {
                return null;
            }
        }

        private long GetCachedSize(string path)
        {
            lock (_cacheLock)
            {
                if (_sizeCache.TryGetValue(path, out var pair) && DateTime.UtcNow - pair.CachedAt < CacheTtl)
                    return pair.Size;
            }
            return -1;
        }

        private void SetCachedSize(string path, long size)
        {
            lock (_cacheLock)
            {
                _sizeCache[path] = (size, DateTime.UtcNow);
            }
        }

        /// <summary>Clears the size cache (e.g. after user requests refresh).</summary>
        public void ClearCache()
        {
            lock (_cacheLock)
            {
                _sizeCache.Clear();
            }
        }
    }
}
