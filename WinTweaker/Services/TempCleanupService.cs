using System;
using System.Collections.Generic;
using System.IO;
using WinTweaker.Models;

namespace WinTweaker.Services
{
    public class TempCleanupService
    {
        private static readonly TimeSpan DefaultMinAge = TimeSpan.FromMinutes(10);

        /// <summary>Full, normalised temp root with a trailing separator, or null when it cannot be resolved safely.</summary>
        private static string? GetTempRoot()
        {
            try
            {
                var full = Path.GetFullPath(Path.GetTempPath());
                if (string.IsNullOrWhiteSpace(full))
                    return null;

                var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                // Refuse to operate on a drive root (e.g. TEMP=C:\) — that is never a real temp folder.
                var pathRoot = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(trimmed) ||
                    (pathRoot != null && string.Equals(
                        pathRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                return trimmed + Path.DirectorySeparatorChar;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>True when <paramref name="path"/> is strictly inside the temp root (lexically, after normalisation).</summary>
        private static bool IsUnderRoot(string path, string rootWithSeparator)
        {
            try
            {
                var full = Path.GetFullPath(path);
                return full.Length > rootWithSeparator.Length &&
                       full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsReparsePoint(FileSystemInfo info)
        {
            try
            {
                return (info.Attributes & FileAttributes.ReparsePoint) != 0;
            }
            catch
            {
                // If attributes cannot be read, treat as unsafe.
                return true;
            }
        }

        /// <summary>
        /// True when any directory between the temp root (exclusive) and <paramref name="path"/> (inclusive when it is a
        /// directory) is a junction/symlink. Protects against a link being swapped in between scan and delete.
        /// </summary>
        private static bool HasReparsePointInChain(string path, string rootWithSeparator, bool includeSelf)
        {
            try
            {
                var full = Path.GetFullPath(path);
                var current = includeSelf ? full : Path.GetDirectoryName(full);
                while (!string.IsNullOrEmpty(current) &&
                       current.Length >= rootWithSeparator.Length &&
                       current.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    var di = new DirectoryInfo(current);
                    if (di.Exists && IsReparsePoint(di))
                        return true;
                    current = Path.GetDirectoryName(current);
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        public TempCleanupResult ScanUserTemp(TimeSpan? minAge = null)
        {
            var effectiveMinAge = minAge ?? DefaultMinAge;
            var cutoff = DateTime.UtcNow - effectiveMinAge;

            var result = new TempCleanupResult
            {
                ScanTime = DateTimeOffset.Now
            };

            var tempRoot = GetTempRoot();
            if (tempRoot == null)
            {
                return result;
            }

            try
            {
                if (!Directory.Exists(tempRoot))
                {
                    return result;
                }

                var dirsToVisit = new Stack<string>();
                dirsToVisit.Push(tempRoot);

                var seenDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                while (dirsToVisit.Count > 0)
                {
                    var currentDir = dirsToVisit.Pop();

                    if (!seenDirectories.Add(currentDir))
                    {
                        continue;
                    }

                    try
                    {
                        var currentInfo = new DirectoryInfo(currentDir);

                        foreach (var info in currentInfo.EnumerateFiles())
                        {
                            try
                            {
                                // Never follow or delete links (symlinks, cloud placeholders, etc.).
                                if (IsReparsePoint(info))
                                {
                                    continue;
                                }

                                if (!IsUnderRoot(info.FullName, tempRoot))
                                {
                                    continue;
                                }

                                if (info.LastWriteTimeUtc > cutoff)
                                {
                                    // Skip very recent files to reduce risk of interfering with active operations.
                                    continue;
                                }

                                var length = info.Length;
                                result.CandidateFiles.Add(info.FullName);
                                result.FileCount++;
                                result.TotalSizeBytes += length;
                            }
                            catch
                            {
                                // Ignore inaccessible files.
                            }
                        }

                        foreach (var dirInfo in currentInfo.EnumerateDirectories())
                        {
                            try
                            {
                                // Junctions / directory symlinks point outside %TEMP%: never descend, never delete.
                                if (IsReparsePoint(dirInfo))
                                {
                                    continue;
                                }

                                if (!IsUnderRoot(dirInfo.FullName, tempRoot))
                                {
                                    continue;
                                }

                                dirsToVisit.Push(dirInfo.FullName);
                                result.CandidateDirectories.Add(dirInfo.FullName);
                            }
                            catch
                            {
                                // Ignore inaccessible directories.
                            }
                        }
                    }
                    catch
                    {
                        // Ignore directories we cannot access.
                    }
                }

                result.DirectoryCount = result.CandidateDirectories.Count;
            }
            catch
            {
                // If something unexpected happens, return whatever we collected so far.
            }

            return result;
        }

        public TempCleanupResult CleanUserTemp(TempCleanupResult previousScan)
        {
            var result = new TempCleanupResult
            {
                ScanTime = previousScan.ScanTime,
                FileCount = previousScan.FileCount,
                DirectoryCount = previousScan.DirectoryCount,
                TotalSizeBytes = previousScan.TotalSizeBytes
            };

            var tempRoot = GetTempRoot();
            if (tempRoot == null)
            {
                result.SkippedFileCount = previousScan.CandidateFiles.Count;
                return result;
            }

            // Delete files first.
            foreach (var file in previousScan.CandidateFiles)
            {
                try
                {
                    // Re-validate at delete time: still inside %TEMP%, not a link, and not reached through a link.
                    if (!IsUnderRoot(file, tempRoot))
                    {
                        result.SkippedFileCount++;
                        continue;
                    }

                    var info = new FileInfo(file);
                    if (!info.Exists)
                    {
                        result.SkippedFileCount++;
                        continue;
                    }

                    if (IsReparsePoint(info) || HasReparsePointInChain(file, tempRoot, includeSelf: false))
                    {
                        result.SkippedFileCount++;
                        continue;
                    }

                    long length = 0;
                    try
                    {
                        length = info.Length;
                    }
                    catch
                    {
                        // If we can't read length, still attempt delete but we won't count size.
                    }

                    // A read-only leftover is still a leftover: clear the flag so it can be removed.
                    if (info.IsReadOnly)
                        info.IsReadOnly = false;

                    File.Delete(file);

                    result.DeletedFileCount++;
                    result.FreedSizeBytes += length;
                }
                catch
                {
                    result.SkippedFileCount++;
                }
            }

            // Then try to delete empty directories (best-effort), deepest first so parents become empty.
            var directories = new List<string>(previousScan.CandidateDirectories);
            directories.Sort((a, b) => b.Length.CompareTo(a.Length));

            foreach (var dir in directories)
            {
                try
                {
                    if (!IsUnderRoot(dir, tempRoot))
                    {
                        continue;
                    }

                    if (!Directory.Exists(dir))
                    {
                        continue;
                    }

                    if (HasReparsePointInChain(dir, tempRoot, includeSelf: true))
                    {
                        continue;
                    }

                    // Only delete if empty to be conservative.
                    using (var entries = Directory.EnumerateFileSystemEntries(dir).GetEnumerator())
                    {
                        if (entries.MoveNext())
                        {
                            continue;
                        }
                    }

                    Directory.Delete(dir, false);
                }
                catch
                {
                    // Ignore directories we cannot delete.
                }
            }

            return result;
        }

        /// <summary>Clear thumbnail cache in user profile. Returns bytes freed.</summary>
        public long CleanThumbnailCache()
        {
            long freed = 0;
            try
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(localAppData))
                    return 0;
                var explorerPath = Path.Combine(localAppData, "Microsoft", "Windows", "Explorer");
                if (!Directory.Exists(explorerPath))
                    return 0;

                // The cache is a set of FILES (thumbcache_*.db, iconcache_*.db), not directories.
                foreach (var pattern in new[] { "thumbcache_*.db", "iconcache_*.db" })
                {
                    IEnumerable<FileInfo> files;
                    try
                    {
                        files = new DirectoryInfo(explorerPath).EnumerateFiles(pattern, SearchOption.TopDirectoryOnly);
                    }
                    catch
                    {
                        continue;
                    }

                    try
                    {
                        foreach (var info in files)
                        {
                            try
                            {
                                if (IsReparsePoint(info))
                                    continue;
                                var len = info.Length;
                                File.Delete(info.FullName);
                                freed += len;
                            }
                            catch
                            {
                                // Explorer keeps most of these open; locked files are simply skipped.
                            }
                        }
                    }
                    catch
                    {
                        // Enumeration failed part-way; keep what we freed so far.
                    }
                }
            }
            catch { }
            return freed;
        }
    }
}
