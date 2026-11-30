using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneSearchPolicy : ModelBase
    {
        public string Scope { get; set; }
        public string Strategy { get; set; } = "oldest-search-first";
        public bool MonitoredOnly { get; set; } = true;
        public string IncludeTags { get; set; }
        public string SkipTags { get; set; }
        public int GraceHours { get; set; }
        public bool FollowMovieAvailability { get; set; } = true;
        public int MinimumCycleHours { get; set; } = 24;
        public bool QuietHoursEnabled { get; set; }
        public string QuietStart { get; set; } = "23:00";
        public string QuietEnd { get; set; } = "07:00";
        public string TvSearchMode { get; set; } = "episodes";
        public bool UseQualityCutoff { get; set; } = true;
        public bool UseCustomFormatScore { get; set; }
        public bool IgnoreStruckDownloads { get; set; }
        public bool RestNoGrabItems { get; set; }
        public int MaxRestDays { get; set; } = 30;
    }

    public class HygieneSearchCycle : ModelBase
    {
        public string Scope { get; set; }
        public int Number { get; set; } = 1;
        public DateTime StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public double? PreviousDurationSeconds { get; set; }
        public DateTime? LastAttemptAt { get; set; }
        public string Seed { get; set; }
    }

    public class HygieneSearchItemState : ModelBase
    {
        public string Scope { get; set; }
        public string Key { get; set; }
        public int LastCycle { get; set; }
        public DateTime LastAttemptAt { get; set; }
        public string Outcome { get; set; }
        public int NoGrabCount { get; set; }
        public int RestUntilCycle { get; set; }
        public DateTime? RestUntilAt { get; set; }
        public string Reservation { get; set; }
    }

    public class HygieneSearchCandidate
    {
        public string Key { get; set; }
        public int ItemId { get; set; }
        public int ParentId { get; set; }
        public int? SeasonNumber { get; set; }
        public string Title { get; set; }
        public string ContentKind { get; set; }
        public string ParentTitle { get; set; }
        public List<int> ItemIds { get; set; } = new();
        public bool Monitored { get; set; }
        public bool Missing { get; set; }
        public bool Eligible { get; set; }
        public string Reason { get; set; }
        public DateTime Added { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public DateTime? LastSearchTime { get; set; }
        public HashSet<int> Tags { get; set; } = new();
        public double? CustomFormatGap { get; set; }
    }

    public class HygieneSearchCyclePreview
    {
        public bool HasStarted { get; set; }
        public string Scope { get; set; }
        public int Cycle { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? NextCycleAt { get; set; }
        public double? PreviousDurationSeconds { get; set; }
        public string PauseReason { get; set; }
        public int Searched { get; set; }
        public int Remaining { get; set; }
        public int Resting { get; set; }
        public List<HygieneSearchCandidate> Next { get; set; } = new();
        public List<HygieneSearchCandidate> Excluded { get; set; } = new();
    }

    public class HygieneSearchReservation
    {
        public string Scope { get; set; }
        public string Token { get; set; }
        public HygieneSearchCandidate Candidate { get; set; }
        public string PauseReason { get; set; }
    }

    public class HygieneSearchAttempt : ModelBase
    {
        public string ParentTitle { get; set; }
        public string Scope { get; set; }
        public string Key { get; set; }
        public int ItemId { get; set; }
        public int ParentId { get; set; }
        public string Title { get; set; }
        public string ContentKind { get; set; }
        public string Outcome { get; set; }
        public string Reason { get; set; }
        public bool DryRun { get; set; }
        public int Grabbed { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
    }

    public class HygieneSearchSchedule
    {
        public bool Enabled { get; set; }
        public int IntervalMinutes { get; set; } = 60;
        public int ActiveDownloadLimit { get; set; } = 5;
        public int RecentGrabHours { get; set; } = 24;
    }
}
