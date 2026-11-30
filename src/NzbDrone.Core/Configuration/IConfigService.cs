using System.Collections.Generic;
using NzbDrone.Common.Http.Proxy;
using NzbDrone.Core.Movies.MediaFiles;
using NzbDrone.Core.Movies.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Security;

namespace NzbDrone.Core.Configuration
{
    public interface IConfigService
    {
        void SaveConfigDictionary(Dictionary<string, object> configValues);

        bool IsDefined(string key);

        // Download Client
        string DownloadClientWorkingFolders { get; set; }
        int DownloadClientHistoryLimit { get; set; }
        int CheckForFinishedDownloadInterval { get; set; }

        // Completed/Failed Download Handling (Download client)
        bool EnableCompletedDownloadHandling { get; set; }

        // Hygiene's action executor is globally disabled until an administrator opts in.
        bool HygieneActionsEnabled { get; set; }
        bool HygieneCleanupEnabled { get; set; }
        string HygieneSchedules { get; set; }
        int HygieneCleanupIntervalMinutes { get; set; }
        bool HygieneConnectivityCheckEnabled { get; set; }
        string HygieneConnectivityCheckUrl { get; set; }
        bool HygieneResumeErroredEnabled { get; set; }
        bool HygieneContentInspectionEnabled { get; set; }
        string HygieneContentMediaPolicies { get; set; }
        bool HygieneContentActionsEnabled { get; set; }
        bool HygieneContentDeleteSourceFiles { get; set; }
        string HygieneContentPrivateAction { get; set; }
        string HygieneContentIgnoredDownloads { get; set; }
        bool HygieneProcessUnmappedQueueEnabled { get; set; }
        bool HygieneProcessUnmappedContentEnabled { get; set; }
        bool HygieneImportRescuePrivateEnabled { get; set; }
        string HygieneContentPatterns { get; set; }
        string HygieneContentPatternSource { get; set; }
        string HygieneContentListType { get; set; }
        bool HygieneContentDeleteIfAnyFileBlocked { get; set; }
        string HygieneExcludedFileNames { get; set; }
        string HygieneExcludedFileNamesSource { get; set; }
        bool HygieneExcludedFileNamesSyncEnabled { get; set; }
        bool HygieneSearchEnabled { get; set; }
        bool HygieneSearchDryRun { get; set; }
        bool HygieneSearchRoundRobin { get; set; }
        bool ProactiveTvUpgradeEnabled { get; set; }
        int ProactiveTvUpgradeIntervalMinutes { get; set; }
        int ProactiveTvUpgradeActiveDownloadLimit { get; set; }
        int ProactiveTvUpgradeRecentGrabHours { get; set; }
        bool ProactiveMusicUpgradeEnabled { get; set; }
        int ProactiveMusicUpgradeIntervalMinutes { get; set; }
        int ProactiveMusicUpgradeActiveDownloadLimit { get; set; }
        int ProactiveMusicUpgradeRecentGrabHours { get; set; }
        bool ProactiveTvSearchEnabled { get; set; }
        bool ProactiveMovieSearchEnabled { get; set; }
        int ProactiveMovieSearchIntervalMinutes { get; set; }
        int ProactiveMovieActiveDownloadLimit { get; set; }
        int ProactiveMovieRecentGrabHours { get; set; }
        int ProactiveTvSearchIntervalMinutes { get; set; }
        int ProactiveTvActiveDownloadLimit { get; set; }
        int ProactiveTvRecentGrabHours { get; set; }
        bool ProactiveMusicSearchEnabled { get; set; }
        int ProactiveMusicSearchIntervalMinutes { get; set; }
        int ProactiveMusicActiveDownloadLimit { get; set; }
        int ProactiveMusicRecentGrabHours { get; set; }
        bool ProactiveMovieUpgradeEnabled { get; set; }
        int ProactiveMovieUpgradeIntervalMinutes { get; set; }
        int ProactiveMovieUpgradeActiveDownloadLimit { get; set; }
        int ProactiveMovieUpgradeRecentGrabHours { get; set; }

        bool AutoRedownloadFailed { get; set; }
        bool AutoRedownloadFailedFromInteractiveSearch { get; set; }

        // Media Management
        bool AutoUnmonitorPreviouslyDownloadedMovies { get; set; }
        bool AutoUnmonitorPreviouslyDownloadedEpisodes { get; set; }
        bool AutoUnmonitorPreviouslyDownloadedTracks { get; set; }
        string RecycleBin { get; set; }
        int RecycleBinCleanupDays { get; set; }
        ProperDownloadTypes DownloadPropersAndRepacks { get; set; }
        bool CreateEmptyMovieFolders { get; set; }
        bool CreateEmptySeriesFolders { get; set; }
        bool CreateEmptyArtistFolders { get; set; }
        TrackFileDateType TrackFileDate { get; set; }
        AllowFingerprinting AllowFingerprinting { get; set; }
        WriteAudioTagsType WriteAudioTags { get; set; }
        bool ScrubAudioTags { get; set; }
        bool EmbedCoverArt { get; set; }
        bool AnimeStandardFormatSearch { get; set; }
        SeasonPackUpgradeType SeasonPackUpgrade { get; set; }
        int SeasonPackUpgradeThreshold { get; set; }
        EpisodeTitleRequiredType EpisodeTitleRequired { get; set; }
        string UserRejectedExtensions { get; set; }
        EpisodeFileDateType EpisodeFileDate { get; set; }
        bool DeleteEmptyFolders { get; set; }
        FileDateType FileDate { get; set; }
        bool SkipFreeSpaceCheckWhenImporting { get; set; }
        int MinimumFreeSpaceWhenImporting { get; set; }
        bool CopyUsingHardlinks { get; set; }
        bool EnableMediaInfo { get; set; }
        bool UseScriptImport { get; set; }
        string ScriptImportPath { get; set; }
        bool ImportExtraFiles { get; set; }
        string ExtraFileExtensions { get; set; }
        RescanAfterRefreshType RescanAfterRefresh { get; set; }

        // Music: base URL of the artist and album metadata service; empty uses the Lidarr project's.
        string MusicMetadataSource { get; set; }
        bool AutoRenameFolders { get; set; }

        // Permissions (Media Management)
        bool SetPermissionsLinux { get; set; }
        string ChmodFolder { get; set; }
        string ChownGroup { get; set; }

        // Indexers
        int Retention { get; set; }
        int RssSyncInterval { get; set; }
        int MaximumSize { get; set; }
        int MinimumAge { get; set; }

        bool PreferIndexerFlags { get; set; }

        int AvailabilityDelay { get; set; }

        bool AllowHardcodedSubs { get; set; }
        string WhitelistedHardcodedSubs { get; set; }

        int IndexerHistoryCleanupDays { get; set; }
        bool LogIndexerResponse { get; set; }

        string ListSyncLevel { get; set; }

        // Metadata Provider
        TMDbCountryCode CertificationCountry { get; set; }

        // UI
        int FirstDayOfWeek { get; set; }
        string CalendarWeekColumnHeader { get; set; }
        MovieRuntimeFormatType MovieRuntimeFormat { get; set; }

        string ShortDateFormat { get; set; }
        string LongDateFormat { get; set; }
        string TimeFormat { get; set; }
        bool ShowRelativeDates { get; set; }
        bool EnableColorImpairedMode { get; set; }
        int MovieInfoLanguage { get; set; }
        int UILanguage { get; set; }

        // Internal
        bool CleanupMetadataImages { get; set; }
        string PlexClientIdentifier { get; }

        // Forms Auth
        string RijndaelPassphrase { get; }
        string HmacPassphrase { get; }
        string RijndaelSalt { get; }
        string HmacSalt { get; }

        // Proxy
        bool ProxyEnabled { get; }
        ProxyType ProxyType { get; }
        string ProxyHostname { get; }
        int ProxyPort { get; }
        string ProxyUsername { get; }
        string ProxyPassword { get; }
        string ProxyBypassFilter { get; }
        bool ProxyBypassLocalAddresses { get; }

        // Backups
        string BackupFolder { get; }
        int BackupInterval { get; }
        int BackupRetention { get; }

        CertificateValidationType CertificateValidation { get; }
        string ApplicationUrl { get; }
    }
}
