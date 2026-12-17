using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using WinTweaker.Services;

namespace WinTweaker.Models
{
    /// <summary>
    /// Represents a file or folder in the storage analyzer (drill-down view).
    /// Size can be calculated in background; use IsCalculating and SizeDisplay for UI.
    /// </summary>
    public sealed class StorageEntry : INotifyPropertyChanged
    {
        private string _sizeDisplay = string.Empty;
        private string _percentOfParentDisplay = string.Empty;
        private bool _isCalculating;
        private bool _accessDenied;
        private long _sizeBytes = -1;

        public string Name { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public bool IsFolder { get; set; }
        public int ItemCount { get; set; }
        public DateTime? LastModified { get; set; }

        /// <summary>Localized type (Folder/File) for display.</summary>
        public string TypeDisplay => IsFolder ? LocalizationService.Instance["Type_Folder"] : LocalizationService.Instance["Type_File"];

        /// <summary>Size text or status: Calculating…, Access denied, Unknown size, or formatted size.</summary>
        public string SizeDisplayOrStatus
        {
            get
            {
                if (IsCalculating) return LocalizationService.Instance["Status_Calculating"];
                if (AccessDenied) return LocalizationService.Instance["Status_AccessDenied"];
                if (SizeBytes < 0) return LocalizationService.Instance["Status_UnknownSize"];
                return SizeDisplay;
            }
        }

        /// <summary>Formatted last modified date for display.</summary>
        public string FormattedModified => LastModified.HasValue ? LastModified.Value.ToLocalTime().ToString("g") : string.Empty;

        /// <summary>Item count for display: "-" for folders with unknown count, count or "1" for files.</summary>
        public string ItemCountDisplay => IsFolder ? (ItemCount == 0 ? "-" : ItemCount.ToString()) : "1";

        /// <summary>Raw size in bytes; -1 if unknown or calculating.</summary>
        public long SizeBytes
        {
            get => _sizeBytes;
            set
            {
                if (_sizeBytes == value) return;
                _sizeBytes = value;
                OnPropertyChanged();
                SizeDisplay = FormatSize(value);
                OnPropertyChanged(nameof(SizeDisplayOrStatus));
            }
        }

        /// <summary>Percentage of parent folder size (0–100). Only meaningful when parent total is known.</summary>
        public double PercentOfParent { get; set; }

        public string SizeDisplay
        {
            get => _sizeDisplay;
            set
            {
                if (_sizeDisplay == value) return;
                _sizeDisplay = value;
                OnPropertyChanged();
            }
        }

        public string PercentOfParentDisplay
        {
            get => _percentOfParentDisplay;
            set
            {
                if (_percentOfParentDisplay == value) return;
                _percentOfParentDisplay = value;
                OnPropertyChanged();
            }
        }

        public bool IsCalculating
        {
            get => _isCalculating;
            set
            {
                if (_isCalculating == value) return;
                _isCalculating = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SizeDisplayOrStatus));
            }
        }

        public bool AccessDenied
        {
            get => _accessDenied;
            set
            {
                if (_accessDenied == value) return;
                _accessDenied = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SizeDisplayOrStatus));
            }
        }

        public void SetPercentOfParent(double percent)
        {
            PercentOfParent = percent;
            PercentOfParentDisplay = percent >= 0 ? $"{percent:F1}%" : string.Empty;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 0) return string.Empty;
            const long gb = 1024L * 1024L * 1024L;
            const long mb = 1024L * 1024L;
            const long kb = 1024L;
            if (bytes >= gb) return $"{bytes / (double)gb:F2} GB";
            if (bytes >= mb) return $"{bytes / (double)mb:F2} MB";
            if (bytes >= kb) return $"{bytes / (double)kb:F2} KB";
            return $"{bytes} B";
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
