using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneCleanupCommand : Command
    {
    }

    public class HygieneSeedingRule : ModelBase
    {
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public int Priority { get; set; }
        public int DownloadClientId { get; set; }
        public string Categories { get; set; }
        public string TrackerPatterns { get; set; }
        public string TagsAny { get; set; }
        public string TagsAll { get; set; }
        public string Privacy { get; set; } = "public";
        public double MaxRatio { get; set; } = 2;
        public double MinSeedHours { get; set; } = 24;
        public double MaxSeedHours { get; set; } = -1;
        public int MinSeeders { get; set; }
        public double InactiveDays { get; set; } = -1;
        public string Action { get; set; } = "stop";
        public bool DeleteSourceFiles { get; set; }
    }

    public class HygieneCleanupClient : ModelBase
    {
        public int DownloadClientId { get; set; }
        public bool Enabled { get; set; }
        public string IgnoredDownloads { get; set; }
        public bool UnlinkedEnabled { get; set; }
        public string UnlinkedCategories { get; set; }
        public string UnlinkedTarget { get; set; }
        public bool UnlinkedUseTag { get; set; }
        public string IgnoredLinkRoots { get; set; }
        public bool DeadEnabled { get; set; }
        public string DeadCategories { get; set; }
        public string DeadTarget { get; set; }
        public bool DeadUseTag { get; set; }
        public int DeadStrikeLimit { get; set; } = 3;
        public bool OrphanEnabled { get; set; }
        public string ScanRoots { get; set; }
        public string QuarantineRoot { get; set; }
        public string ExcludePatterns { get; set; }
        public int MinimumAgeHours { get; set; } = 24;
        public int? PurgeAfterHours { get; set; }
    }

    public class HygieneCleanupAction : ModelBase
    {
        public int DownloadClientId { get; set; }
        public string DownloadId { get; set; }
        public int? RuleId { get; set; }
        public string Title { get; set; }
        public string Operation { get; set; }
        public string Status { get; set; }
        public string Reason { get; set; }
        public string RecoveryPath { get; set; }
        public string SourcePath { get; set; }
        public string QuarantinePath { get; set; }
        public string Manifest { get; set; }
        public string ClientRemovalStatus { get; set; }
        public string SourceDeletionStatus { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class HygieneDeadState : ModelBase
    {
        public int DownloadClientId { get; set; }
        public string DownloadId { get; set; }
        public int Strikes { get; set; }
        public DateTime LastObservedAt { get; set; }
    }

    public class HygieneCleanupCandidate
    {
        public string Key { get; set; }
        public int DownloadClientId { get; set; }
        public string DownloadClient { get; set; }
        public string DownloadId { get; set; }
        public string Title { get; set; }
        public int? RuleId { get; set; }
        public string RuleName { get; set; }
        public string Operation { get; set; }
        public string Reason { get; set; }
        public bool Eligible { get; set; }
        public bool WouldAct { get; set; }
        public bool DeleteSourceFiles { get; set; }
        public string SourcePath { get; set; }
        public string Target { get; set; }
        public bool UseTag { get; set; }
        public int? Strikes { get; set; }
        public int? StrikeLimit { get; set; }
    }

    public class HygieneClientInventory
    {
        public int DownloadClientId { get; set; }
        public string Name { get; set; }
        public bool Available { get; set; }
        public bool SupportsSeeding { get; set; }
        public bool SupportsTags { get; set; }
        public string Error { get; set; }
        [Newtonsoft.Json.JsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        public List<HygieneTransfer> Transfers { get; set; } = new();
    }

    public class HygieneCleanupPreview
    {
        public DateTime GeneratedAt { get; set; }
        public bool ActionsEnabled { get; set; }
        public bool ConnectivityUnavailable { get; set; }
        public List<HygieneClientInventory> Clients { get; set; } = new();
        public List<HygieneCleanupCandidate> Candidates { get; set; } = new();
    }
}
