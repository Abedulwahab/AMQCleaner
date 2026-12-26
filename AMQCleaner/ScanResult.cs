using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AMQCleaner
{
    public enum CleanupKind
    {
        OldTemp, Nvidia, Npm, Pip, VsCodeVsix, VsCodeData,
        DartAnalysis, DartPackageDetails
    }

    internal sealed record FileCandidate(string Path, long Length,
        DateTime CreatedUtc, DateTime ModifiedUtc);

    public sealed class ScanResult : INotifyPropertyChanged
    {
        private bool isSelected;

        public CleanupKind Kind { get; init; }
        public string Name { get; init; } = "";
        public string FolderPath { get; init; } = "";
        public long TotalBytes { get; init; }
        public long CandidateBytes { get; init; }
        public bool CanClean { get; init; }
        public string Status { get; init; } = "";
        internal List<FileCandidate> Candidates { get; init; } = new();

        public double TotalMB => TotalBytes / 1048576.0;
        public double CandidateMB => CandidateBytes / 1048576.0;
        public bool IsSelected
        {
            get => isSelected;
            set
            {
                bool next = CanClean && value;
                if (isSelected == next) return;
                isSelected = next;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed record CleanupOutcome(string Name, long BytesRemoved,
        int Deleted, int Skipped, string Detail);
}
