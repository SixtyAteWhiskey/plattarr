using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneEventEntry : ModelBase
    {
        public HygieneEventEntry Snapshot() => (HygieneEventEntry)MemberwiseClone();

        [JsonIgnore]
        public string DeduplicationKey { get; set; }
        public string EventType { get; set; }
        public string Reason { get; set; }
        public int MediaKind { get; set; }
        public int ReferenceId { get; set; }
        public int Count { get; set; } = 1;
        public int Grabbed { get; set; }
        public int Upgrades { get; set; }
        public double? DurationSeconds { get; set; }
        public bool DryRun { get; set; }
        public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
        public string NotificationStatus { get; set; } = "pending";
    }

    public class HygieneEventRecorded : IEvent
    {
        public int Id { get; set; }
    }

    public class HygieneEventAggregate
    {
        public string EventType { get; set; }
        public string Reason { get; set; }
        public int MediaKind { get; set; }
        public long Events { get; set; }
        public long Count { get; set; }
        public long Grabbed { get; set; }
        public long Upgrades { get; set; }
        public DateTime LastOccurredAt { get; set; }
    }

    public static class HygieneEventTypes
    {
        public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
        {
            ["FailedImportStrike"] = "Failed import strike",
            ["StalledStrike"] = "Stalled download strike",
            ["SlowSpeedStrike"] = "Slow download strike",
            ["SlowTimeStrike"] = "Download time limit strike",
            ["DownloadingMetadataStrike"] = "Torrent metadata strike",
            ["ErroredStrike"] = "Errored download strike",
            ["WarningStrike"] = "Download warning strike",
            ["UnstableStrike"] = "Repeatedly slow or stalled strike",
            ["DeadTorrentStrike"] = "Dead tracker strike",
            ["StrikeReset"] = "Download recovered",
            ["ResumeRequested"] = "Errored torrent resume requested",
            ["ResumeFailed"] = "Errored torrent resume failed",
            ["QueueItemDeleted"] = "Queue download removed",
            ["DownloadCleaned"] = "Completed download removed",
            ["DownloadStopped"] = "Completed torrent stopped",
            ["CategoryChanged"] = "Download category or tag changed",
            ["FilesSkipped"] = "Blocked files skipped",
            ["OrphanQuarantined"] = "Orphan download quarantined",
            ["OrphanRestored"] = "Quarantined download restored",
            ["OrphanPurged"] = "Quarantined files deleted",
            ["SearchTriggered"] = "Automatic search started",
            ["SearchCompleted"] = "Automatic search completed",
            ["SearchFailed"] = "Automatic search failed",
            ["SearchItemGrabbed"] = "Automatic search grabbed a release",
            ["ForceImported"] = "Guarded import confirmed",
            ["SeekerCycleCompleted"] = "Automatic search cycle completed",
            ["JobCompleted"] = "Hygiene run completed",
            ["JobFailed"] = "Hygiene run failed"
        };
    }
}
