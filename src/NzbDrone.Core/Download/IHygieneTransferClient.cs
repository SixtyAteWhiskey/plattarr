using System;
using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.Download
{
    public class HygieneTransfer
    {
        public string DownloadId { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string[] Tags { get; set; } = Array.Empty<string>();
        public string[] Trackers { get; set; } = Array.Empty<string>();
        public bool? IsPrivate { get; set; }
        public bool Completed { get; set; }
        public bool Stopped { get; set; }
        public bool Errored { get; set; }
        public double? Ratio { get; set; }
        public long? SeedingSeconds { get; set; }
        public int? Seeders { get; set; }
        public DateTime? LastActivity { get; set; }
        public bool? TrackerUnregistered { get; set; }
        public string ContentPath { get; set; }
        public bool ProtectRootOnly { get; set; }
    }

    public class HygieneTransferFile
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public int Priority { get; set; }
    }

    // An unfiltered inventory is required to protect cross-seeds and orphan scans.
    // A missing metric is unknown, never evidence that a deletion guard passed.
    public interface IHygieneInventoryClient
    {
        List<HygieneTransfer> GetHygieneTransfers();
    }

    public interface IHygieneTransferClient : IHygieneInventoryClient
    {
        void SetHygieneStopped(string downloadId, bool stopped);
        bool SupportsHygieneTags { get; }
        void MarkHygieneTransfer(string downloadId, string value, bool useTag);
    }

    public static class HygieneFileSelection
    {
        public static List<int> Select(IReadOnlyCollection<HygieneTransferFile> files, IReadOnlyCollection<string> blocked, IReadOnlyCollection<string> allowed)
        {
            if (files == null || blocked == null || allowed == null || blocked.Count == 0 || allowed.Count == 0)
            {
                return null;
            }

            var expected = new HashSet<string>(blocked.Concat(allowed), StringComparer.Ordinal);
            if (expected.Count != blocked.Count + allowed.Count || expected.Count != files.Count ||
                files.Select(file => file.Index).Distinct().Count() != files.Count ||
                files.Any(file => !expected.Contains(file.Name)) ||
                files.Select(file => file.Name).Distinct(StringComparer.Ordinal).Count() != files.Count)
            {
                return null;
            }

            return files.Where(file => blocked.Contains(file.Name)).Select(file => file.Index).ToList();
        }

        public static bool Verify(IReadOnlyCollection<HygieneTransferFile> files, IReadOnlyCollection<string> blocked, IReadOnlyCollection<string> allowed)
        {
            return Select(files, blocked, allowed) != null &&
                   files.Where(file => blocked.Contains(file.Name)).All(file => file.Priority == 0);
        }
    }
}
