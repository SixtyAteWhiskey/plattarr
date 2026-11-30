using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Queue
{
    public class Queue : ModelBase
    {
        public Queue Snapshot() => (Queue)MemberwiseClone();

        public List<Language> Languages { get; set; }
        public QualityModel Quality { get; set; }
        public decimal Size { get; set; }
        public string Title { get; set; }
        public decimal SizeLeft { get; set; }
        public long? DownloadRateBytesPerSecond { get; set; }
        public bool DownloadClientStalled { get; set; }
        public bool DownloadClientDownloadingMetadata { get; set; }
        public bool DownloadClientAlternateSpeedActive { get; set; }
        public bool DownloadClientNetworkUnavailable { get; set; }
        public bool DownloadClientErrored { get; set; }
        public bool HygieneStruckOnLastObservation { get; set; }
        public bool? HygieneIsPrivate { get; set; }
        public bool HygieneInternetUnavailable { get; set; }
        public bool DownloadClientCanBeRemoved { get; set; }
        public TimeSpan? TimeLeft { get; set; }
        public DateTime? EstimatedCompletionTime { get; set; }
        public DateTime? Added { get; set; }
        public QueueStatus Status { get; set; }
        public TrackedDownloadStatus? TrackedDownloadStatus { get; set; }
        public TrackedDownloadState? TrackedDownloadState { get; set; }
        public List<TrackedDownloadStatusMessage> StatusMessages { get; set; }
        public string DownloadId { get; set; }
        public string DownloadCategory { get; set; }
        public string DownloadTags { get; set; }
        public string DownloadTracker { get; set; }

        // Routing survives even when the module cannot match this download to media.
        public MediaKind? Kind { get; set; }

        // The module's match for the download; null when the download could not be matched.
        public RemoteRelease RemoteRelease { get; set; }
        public DownloadProtocol Protocol { get; set; }
        public string DownloadClient { get; set; }
        public int DownloadClientId { get; set; }
        public bool DownloadClientHasPostImportCategory { get; set; }
        public string Indexer { get; set; }
        public string OutputPath { get; set; }
        public string ErrorMessage { get; set; }
        public string HygieneImportRescueStatus { get; set; }
    }
}
