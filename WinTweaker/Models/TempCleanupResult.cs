using System;
using System.Collections.Generic;

namespace WinTweaker.Models
{
    public class TempCleanupResult
    {
        public DateTimeOffset ScanTime { get; set; }

        public int FileCount { get; set; }
        public int DirectoryCount { get; set; }
        public long TotalSizeBytes { get; set; }

        public int DeletedFileCount { get; set; }
        public int SkippedFileCount { get; set; }
        public long FreedSizeBytes { get; set; }

        public List<string> CandidateFiles { get; } = new List<string>();
        public List<string> CandidateDirectories { get; } = new List<string>();
    }
}

