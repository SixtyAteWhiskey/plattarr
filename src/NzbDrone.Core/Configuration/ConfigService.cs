using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NLog;
using NzbDrone.Common.EnsureThat;
using NzbDrone.Common.Http.Proxy;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies.MediaFiles;
using NzbDrone.Core.Movies.MetadataSource.SkyHook.Resource;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Security;

namespace NzbDrone.Core.Configuration
{
    public enum ConfigKey
    {
        DownloadedMoviesFolder
    }

    public class ConfigService : IConfigService
    {
        private readonly IConfigRepository _repository;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;
        private static Dictionary<string, string> _cache;

        public ConfigService(IConfigRepository repository, IEventAggregator eventAggregator, Logger logger)
        {
            _repository = repository;
            _eventAggregator = eventAggregator;
            _logger = logger;
            _cache = new Dictionary<string, string>();
        }

        private Dictionary<string, object> AllWithDefaults()
        {
            var dict = new Dictionary<string, object>(StringComparer.InvariantCultureIgnoreCase);

            var type = GetType();
            var properties = type.GetProperties();

            foreach (var propertyInfo in properties)
            {
                var value = propertyInfo.GetValue(this, null);
                dict.Add(propertyInfo.Name, value);
            }

            return dict;
        }

        public void SaveConfigDictionary(Dictionary<string, object> configValues)
        {
            var allWithDefaults = AllWithDefaults();

            foreach (var configValue in configValues)
            {
                allWithDefaults.TryGetValue(configValue.Key, out var currentValue);
                if (currentValue == null || configValue.Value == null)
                {
                    continue;
                }

                var equal = configValue.Value.ToString().Equals(currentValue.ToString());

                if (!equal)
                {
                    SetValue(configValue.Key, configValue.Value.ToString());
                }
            }

            _eventAggregator.PublishEvent(new ConfigSavedEvent());
        }

        public bool IsDefined(string key)
        {
            return _repository.Get(key.ToLower()) != null;
        }

        public bool AutoUnmonitorPreviouslyDownloadedMovies
        {
            get { return GetValueBoolean("AutoUnmonitorPreviouslyDownloadedMovies"); }
            set { SetValue("AutoUnmonitorPreviouslyDownloadedMovies", value); }
        }

        public bool AutoUnmonitorPreviouslyDownloadedEpisodes
        {
            get { return GetValueBoolean("AutoUnmonitorPreviouslyDownloadedEpisodes"); }
            set { SetValue("AutoUnmonitorPreviouslyDownloadedEpisodes", value); }
        }

        public bool AutoUnmonitorPreviouslyDownloadedTracks
        {
            get { return GetValueBoolean("AutoUnmonitorPreviouslyDownloadedTracks"); }
            set { SetValue("AutoUnmonitorPreviouslyDownloadedTracks", value); }
        }

        public int Retention
        {
            get { return GetValueInt("Retention", 0); }
            set { SetValue("Retention", value); }
        }

        public string RecycleBin
        {
            get { return GetValue("RecycleBin", string.Empty); }
            set { SetValue("RecycleBin", value); }
        }

        public int RecycleBinCleanupDays
        {
            get { return GetValueInt("RecycleBinCleanupDays", 7); }
            set { SetValue("RecycleBinCleanupDays", value); }
        }

        public int IndexerHistoryCleanupDays
        {
            get { return GetValueInt("IndexerHistoryCleanupDays", 30); }

            set { SetValue("IndexerHistoryCleanupDays", value); }
        }

        public bool LogIndexerResponse
        {
            get { return GetValueBoolean("LogIndexerResponse", false); }

            set { SetValue("LogIndexerResponse", value); }
        }

        public int RssSyncInterval
        {
            get { return GetValueInt("RssSyncInterval", 30); }

            set { SetValue("RssSyncInterval", value); }
        }

        public int AvailabilityDelay
        {
            get { return GetValueInt("AvailabilityDelay", 0); }
            set { SetValue("AvailabilityDelay", value); }
        }

        public string ListSyncLevel
        {
            get { return GetValue("ListSyncLevel", "disabled"); }
            set { SetValue("ListSyncLevel", value); }
        }

        public string ImportExclusions
        {
            get { return GetValue("ImportExclusions", string.Empty); }
            set { SetValue("ImportExclusions", value); }
        }

        public TMDbCountryCode CertificationCountry
        {
            get { return GetValueEnum("CertificationCountry", TMDbCountryCode.US); }

            set { SetValue("CertificationCountry", value); }
        }

        public int MaximumSize
        {
            get { return GetValueInt("MaximumSize", 0); }
            set { SetValue("MaximumSize", value); }
        }

        public int MinimumAge
        {
            get { return GetValueInt("MinimumAge", 0); }

            set { SetValue("MinimumAge", value); }
        }

        public ProperDownloadTypes DownloadPropersAndRepacks
        {
            get { return GetValueEnum("DownloadPropersAndRepacks", ProperDownloadTypes.PreferAndUpgrade); }

            set { SetValue("DownloadPropersAndRepacks", value); }
        }

        public bool EnableCompletedDownloadHandling
        {
            get { return GetValueBoolean("EnableCompletedDownloadHandling", true); }

            set { SetValue("EnableCompletedDownloadHandling", value); }
        }

        public bool HygieneActionsEnabled
        {
            get { return GetValueBoolean("HygieneActionsEnabled", false); }

            set { SetValue("HygieneActionsEnabled", value); }
        }

        public string HygieneSchedules
        {
            get => GetValue("HygieneSchedules", "[]");
            set => SetValue("HygieneSchedules", value);
        }

        public bool HygieneCleanupEnabled
        {
            get => GetValueBoolean("HygieneCleanupEnabled", false);
            set => SetValue("HygieneCleanupEnabled", value);
        }

        public int HygieneCleanupIntervalMinutes
        {
            get => GetValueInt("HygieneCleanupIntervalMinutes", 60);
            set => SetValue("HygieneCleanupIntervalMinutes", value);
        }

        public bool HygieneConnectivityCheckEnabled
        {
            get => GetValueBoolean("HygieneConnectivityCheckEnabled", false);
            set => SetValue("HygieneConnectivityCheckEnabled", value);
        }

        public string HygieneConnectivityCheckUrl
        {
            get => GetValue("HygieneConnectivityCheckUrl", "https://www.gstatic.com/generate_204");
            set => SetValue("HygieneConnectivityCheckUrl", value);
        }

        public bool HygieneResumeErroredEnabled
        {
            get => GetValueBoolean("HygieneResumeErroredEnabled", false);
            set => SetValue("HygieneResumeErroredEnabled", value);
        }

        public bool HygieneSearchEnabled
        {
            get { return GetValueBoolean("HygieneSearchEnabled", true); }
            set { SetValue("HygieneSearchEnabled", value); }
        }

        public bool HygieneSearchDryRun
        {
            get { return GetValueBoolean("HygieneSearchDryRun", false); }
            set { SetValue("HygieneSearchDryRun", value); }
        }

        public bool HygieneSearchRoundRobin
        {
            get { return GetValueBoolean("HygieneSearchRoundRobin", true); }
            set { SetValue("HygieneSearchRoundRobin", value); }
        }

        public bool ProactiveTvUpgradeEnabled
        {
            get { return GetValueBoolean("ProactiveTvUpgradeEnabled", false); }
            set { SetValue("ProactiveTvUpgradeEnabled", value); }
        }

        public int ProactiveTvUpgradeIntervalMinutes
        {
            get { return GetValueInt("ProactiveTvUpgradeIntervalMinutes", 60); }
            set { SetValue("ProactiveTvUpgradeIntervalMinutes", value); }
        }

        public int ProactiveTvUpgradeActiveDownloadLimit
        {
            get { return GetValueInt("ProactiveTvUpgradeActiveDownloadLimit", 5); }
            set { SetValue("ProactiveTvUpgradeActiveDownloadLimit", value); }
        }

        public int ProactiveTvUpgradeRecentGrabHours
        {
            get { return GetValueInt("ProactiveTvUpgradeRecentGrabHours", 24); }
            set { SetValue("ProactiveTvUpgradeRecentGrabHours", value); }
        }

        public bool ProactiveMusicUpgradeEnabled
        {
            get { return GetValueBoolean("ProactiveMusicUpgradeEnabled", false); }
            set { SetValue("ProactiveMusicUpgradeEnabled", value); }
        }

        public int ProactiveMusicUpgradeIntervalMinutes
        {
            get { return GetValueInt("ProactiveMusicUpgradeIntervalMinutes", 60); }
            set { SetValue("ProactiveMusicUpgradeIntervalMinutes", value); }
        }

        public int ProactiveMusicUpgradeActiveDownloadLimit
        {
            get { return GetValueInt("ProactiveMusicUpgradeActiveDownloadLimit", 5); }
            set { SetValue("ProactiveMusicUpgradeActiveDownloadLimit", value); }
        }

        public int ProactiveMusicUpgradeRecentGrabHours
        {
            get { return GetValueInt("ProactiveMusicUpgradeRecentGrabHours", 24); }
            set { SetValue("ProactiveMusicUpgradeRecentGrabHours", value); }
        }

        public bool ProactiveTvSearchEnabled
        {
            get { return GetValueBoolean("ProactiveTvSearchEnabled", false); }
            set { SetValue("ProactiveTvSearchEnabled", value); }
        }

        public bool ProactiveMovieSearchEnabled
        {
            get { return GetValueBoolean("ProactiveMovieSearchEnabled", true); }
            set { SetValue("ProactiveMovieSearchEnabled", value); }
        }

        public int ProactiveMovieSearchIntervalMinutes
        {
            get { return GetValueInt("ProactiveMovieSearchIntervalMinutes", 60); }
            set { SetValue("ProactiveMovieSearchIntervalMinutes", value); }
        }

        public int ProactiveMovieActiveDownloadLimit
        {
            get { return GetValueInt("ProactiveMovieActiveDownloadLimit", 5); }
            set { SetValue("ProactiveMovieActiveDownloadLimit", value); }
        }

        public int ProactiveMovieRecentGrabHours
        {
            get { return GetValueInt("ProactiveMovieRecentGrabHours", 24); }
            set { SetValue("ProactiveMovieRecentGrabHours", value); }
        }

        public int ProactiveTvSearchIntervalMinutes
        {
            get { return GetValueInt("ProactiveTvSearchIntervalMinutes", 60); }
            set { SetValue("ProactiveTvSearchIntervalMinutes", value); }
        }

        public int ProactiveTvActiveDownloadLimit
        {
            get { return GetValueInt("ProactiveTvActiveDownloadLimit", 5); }
            set { SetValue("ProactiveTvActiveDownloadLimit", value); }
        }

        public int ProactiveTvRecentGrabHours
        {
            get { return GetValueInt("ProactiveTvRecentGrabHours", 24); }
            set { SetValue("ProactiveTvRecentGrabHours", value); }
        }

        public bool ProactiveMusicSearchEnabled
        {
            get { return GetValueBoolean("ProactiveMusicSearchEnabled", false); }
            set { SetValue("ProactiveMusicSearchEnabled", value); }
        }

        public int ProactiveMusicSearchIntervalMinutes
        {
            get { return GetValueInt("ProactiveMusicSearchIntervalMinutes", 60); }
            set { SetValue("ProactiveMusicSearchIntervalMinutes", value); }
        }

        public int ProactiveMusicActiveDownloadLimit
        {
            get { return GetValueInt("ProactiveMusicActiveDownloadLimit", 5); }
            set { SetValue("ProactiveMusicActiveDownloadLimit", value); }
        }

        public int ProactiveMusicRecentGrabHours
        {
            get { return GetValueInt("ProactiveMusicRecentGrabHours", 24); }
            set { SetValue("ProactiveMusicRecentGrabHours", value); }
        }

        public bool ProactiveMovieUpgradeEnabled
        {
            get { return GetValueBoolean("ProactiveMovieUpgradeEnabled", false); }
            set { SetValue("ProactiveMovieUpgradeEnabled", value); }
        }

        public int ProactiveMovieUpgradeIntervalMinutes
        {
            get { return GetValueInt("ProactiveMovieUpgradeIntervalMinutes", 60); }
            set { SetValue("ProactiveMovieUpgradeIntervalMinutes", value); }
        }

        public int ProactiveMovieUpgradeActiveDownloadLimit
        {
            get { return GetValueInt("ProactiveMovieUpgradeActiveDownloadLimit", 5); }
            set { SetValue("ProactiveMovieUpgradeActiveDownloadLimit", value); }
        }

        public int ProactiveMovieUpgradeRecentGrabHours
        {
            get { return GetValueInt("ProactiveMovieUpgradeRecentGrabHours", 24); }
            set { SetValue("ProactiveMovieUpgradeRecentGrabHours", value); }
        }

        public string HygieneContentMediaPolicies
        {
            get { return GetValue("HygieneContentMediaPolicies", "[]"); }
            set { SetValue("HygieneContentMediaPolicies", value); }
        }

        public bool HygieneContentInspectionEnabled
        {
            get { return GetValueBoolean("HygieneContentInspectionEnabled", false); }
            set { SetValue("HygieneContentInspectionEnabled", value); }
        }

        public bool HygieneContentActionsEnabled
        {
            get { return GetValueBoolean("HygieneContentActionsEnabled", false); }
            set { SetValue("HygieneContentActionsEnabled", value); }
        }

        public bool HygieneContentDeleteSourceFiles
        {
            get { return GetValueBoolean("HygieneContentDeleteSourceFiles", false); }
            set { SetValue("HygieneContentDeleteSourceFiles", value); }
        }

        public string HygieneContentPrivateAction
        {
            get { return GetValue("HygieneContentPrivateAction", "hold"); }
            set { SetValue("HygieneContentPrivateAction", value); }
        }

        public string HygieneContentIgnoredDownloads
        {
            get { return GetValue("HygieneContentIgnoredDownloads", ""); }
            set { SetValue("HygieneContentIgnoredDownloads", value); }
        }

        public bool HygieneProcessUnmappedQueueEnabled
        {
            get { return GetValueBoolean("HygieneProcessUnmappedQueueEnabled", false); }
            set { SetValue("HygieneProcessUnmappedQueueEnabled", value); }
        }

        public bool HygieneProcessUnmappedContentEnabled
        {
            get { return GetValueBoolean("HygieneProcessUnmappedContentEnabled", false); }
            set { SetValue("HygieneProcessUnmappedContentEnabled", value); }
        }

        public bool HygieneImportRescuePrivateEnabled
        {
            get { return GetValueBoolean("HygieneImportRescuePrivateEnabled", false); }
            set { SetValue("HygieneImportRescuePrivateEnabled", value); }
        }

        public string HygieneContentPatterns
        {
            get { return GetValue("HygieneContentPatterns", ""); }
            set { SetValue("HygieneContentPatterns", value); }
        }

        public string HygieneContentPatternSource
        {
            get { return GetValue("HygieneContentPatternSource", ""); }
            set { SetValue("HygieneContentPatternSource", value); }
        }

        public string HygieneContentListType
        {
            get { return GetValue("HygieneContentListType", "blocklist"); }
            set { SetValue("HygieneContentListType", value); }
        }

        public bool HygieneContentDeleteIfAnyFileBlocked
        {
            get { return GetValueBoolean("HygieneContentDeleteIfAnyFileBlocked", false); }
            set { SetValue("HygieneContentDeleteIfAnyFileBlocked", value); }
        }

        public string HygieneExcludedFileNames
        {
            get { return GetValue("HygieneExcludedFileNames", ""); }
            set { SetValue("HygieneExcludedFileNames", value); }
        }

        public string HygieneExcludedFileNamesSource
        {
            get { return GetValue("HygieneExcludedFileNamesSource", ""); }
            set { SetValue("HygieneExcludedFileNamesSource", value); }
        }

        public bool HygieneExcludedFileNamesSyncEnabled
        {
            get { return GetValueBoolean("HygieneExcludedFileNamesSyncEnabled", false); }
            set { SetValue("HygieneExcludedFileNamesSyncEnabled", value); }
        }

        public bool PreferIndexerFlags
        {
            get { return GetValueBoolean("PreferIndexerFlags", false); }

            set { SetValue("PreferIndexerFlags", value); }
        }

        public bool AllowHardcodedSubs
        {
            get { return GetValueBoolean("AllowHardcodedSubs", false); }

            set { SetValue("AllowHardcodedSubs", value); }
        }

        public string WhitelistedHardcodedSubs
        {
            get { return GetValue("WhitelistedHardcodedSubs", ""); }

            set { SetValue("WhitelistedHardcodedSubs", value); }
        }

        public bool AutoRedownloadFailed
        {
            get { return GetValueBoolean("AutoRedownloadFailed", true); }

            set { SetValue("AutoRedownloadFailed", value); }
        }

        public bool AutoRedownloadFailedFromInteractiveSearch
        {
            get { return GetValueBoolean("AutoRedownloadFailedFromInteractiveSearch", true); }

            set { SetValue("AutoRedownloadFailedFromInteractiveSearch", value); }
        }

        public bool CreateEmptyMovieFolders
        {
            get { return GetValueBoolean("CreateEmptyMovieFolders", false); }

            set { SetValue("CreateEmptyMovieFolders", value); }
        }

        public bool CreateEmptyArtistFolders
        {
            get { return GetValueBoolean("CreateEmptyArtistFolders", false); }

            set { SetValue("CreateEmptyArtistFolders", value); }
        }

        public TrackFileDateType TrackFileDate
        {
            get { return GetValueEnum("TrackFileDate", TrackFileDateType.None); }

            set { SetValue("TrackFileDate", value); }
        }

        public AllowFingerprinting AllowFingerprinting
        {
            // Lidarr defaults to NewFiles. Plattarr's image does not ship fpcalc yet, so the default is Never;
            // the Lidarr values stay selectable for installs that provide fpcalc.
            get { return GetValueEnum("AllowFingerprinting", AllowFingerprinting.Never); }

            set { SetValue("AllowFingerprinting", value); }
        }

        public WriteAudioTagsType WriteAudioTags
        {
            get { return GetValueEnum("WriteAudioTags", WriteAudioTagsType.No); }

            set { SetValue("WriteAudioTags", value); }
        }

        public bool ScrubAudioTags
        {
            get { return GetValueBoolean("ScrubAudioTags", false); }

            set { SetValue("ScrubAudioTags", value); }
        }

        public bool EmbedCoverArt
        {
            get { return GetValueBoolean("EmbedCoverArt", true); }

            set { SetValue("EmbedCoverArt", value); }
        }

        public bool CreateEmptySeriesFolders
        {
            get { return GetValueBoolean("CreateEmptySeriesFolders", false); }

            set { SetValue("CreateEmptySeriesFolders", value); }
        }

        // Also search anime episodes and seasons by standard numbering (S01E02), as Sonarr's indexer
        // setting of the same name does. Off by default, as upstream.
        public bool AnimeStandardFormatSearch
        {
            get { return GetValueBoolean("AnimeStandardFormatSearch", false); }

            set { SetValue("AnimeStandardFormatSearch", value); }
        }

        // TV: how many of the episodes a season pack would replace must be upgrades. All is Sonarr's
        // behavior before it had the setting, so it stays the default.
        public SeasonPackUpgradeType SeasonPackUpgrade
        {
            get { return GetValueEnum("SeasonPackUpgrade", SeasonPackUpgradeType.All); }

            set { SetValue("SeasonPackUpgrade", value); }
        }

        // TV: the percentage of episodes that must be upgrades when SeasonPackUpgrade is Threshold.
        public int SeasonPackUpgradeThreshold
        {
            get { return GetValueInt("SeasonPackUpgradeThreshold", 50); }

            set { SetValue("SeasonPackUpgradeThreshold", value); }
        }

        // TV: when an episode title must be known before an import (Sonarr's default is Always).
        public EpisodeTitleRequiredType EpisodeTitleRequired
        {
            get { return GetValueEnum("EpisodeTitleRequired", EpisodeTitleRequiredType.Always); }

            set { SetValue("EpisodeTitleRequired", value); }
        }

        // TV: file extensions (comma separated) an import rejects. Empty by default.
        public string UserRejectedExtensions
        {
            get { return GetValue("UserRejectedExtensions", string.Empty); }

            set { SetValue("UserRejectedExtensions", value); }
        }

        // TV: Sonarr's FileDate setting. It has its own key because the movie setting's values
        // (cinema and release date) mean something else.
        public EpisodeFileDateType EpisodeFileDate
        {
            get { return GetValueEnum("EpisodeFileDate", EpisodeFileDateType.None); }

            set { SetValue("EpisodeFileDate", value); }
        }

        public bool DeleteEmptyFolders
        {
            get { return GetValueBoolean("DeleteEmptyFolders", false); }

            set { SetValue("DeleteEmptyFolders", value); }
        }

        public FileDateType FileDate
        {
            get { return GetValueEnum("FileDate", FileDateType.None); }

            set { SetValue("FileDate", value); }
        }

        public string DownloadClientWorkingFolders
        {
            get { return GetValue("DownloadClientWorkingFolders", "_UNPACK_|_FAILED_"); }
            set { SetValue("DownloadClientWorkingFolders", value); }
        }

        public int CheckForFinishedDownloadInterval
        {
            get { return GetValueInt("CheckForFinishedDownloadInterval", 1); }

            set { SetValue("CheckForFinishedDownloadInterval", value); }
        }

        public int DownloadClientHistoryLimit
        {
            get { return GetValueInt("DownloadClientHistoryLimit", 60); }

            set { SetValue("DownloadClientHistoryLimit", value); }
        }

        // TODO: Rename to 'Skip Free Space Check'
        public bool SkipFreeSpaceCheckWhenImporting
        {
            get { return GetValueBoolean("SkipFreeSpaceCheckWhenImporting", false); }

            set { SetValue("SkipFreeSpaceCheckWhenImporting", value); }
        }

        public int MinimumFreeSpaceWhenImporting
        {
            get { return GetValueInt("MinimumFreeSpaceWhenImporting", 100); }

            set { SetValue("MinimumFreeSpaceWhenImporting", value); }
        }

        public bool CopyUsingHardlinks
        {
            get { return GetValueBoolean("CopyUsingHardlinks", true); }

            set { SetValue("CopyUsingHardlinks", value); }
        }

        public bool EnableMediaInfo
        {
            get { return GetValueBoolean("EnableMediaInfo", true); }

            set { SetValue("EnableMediaInfo", value); }
        }

        public bool UseScriptImport
        {
            get { return GetValueBoolean("UseScriptImport", false); }

            set { SetValue("UseScriptImport", value); }
        }

        public string ScriptImportPath
        {
            get { return GetValue("ScriptImportPath"); }

            set { SetValue("ScriptImportPath", value); }
        }

        public bool ImportExtraFiles
        {
            get { return GetValueBoolean("ImportExtraFiles", false); }

            set { SetValue("ImportExtraFiles", value); }
        }

        public string ExtraFileExtensions
        {
            get { return GetValue("ExtraFileExtensions", "srt"); }

            set { SetValue("ExtraFileExtensions", value); }
        }

        public bool AutoRenameFolders
        {
            get { return GetValueBoolean("AutoRenameFolders", false); }

            set { SetValue("AutoRenameFolders", value); }
        }

        public RescanAfterRefreshType RescanAfterRefresh
        {
            get { return GetValueEnum("RescanAfterRefresh", RescanAfterRefreshType.Always); }

            set { SetValue("RescanAfterRefresh", value); }
        }

        public string MusicMetadataSource
        {
            get { return GetValue("MusicMetadataSource", ""); }

            set { SetValue("MusicMetadataSource", value); }
        }

        public bool SetPermissionsLinux
        {
            get { return GetValueBoolean("SetPermissionsLinux", false); }

            set { SetValue("SetPermissionsLinux", value); }
        }

        public string ChmodFolder
        {
            get { return GetValue("ChmodFolder", "755"); }

            set { SetValue("ChmodFolder", value); }
        }

        public string ChownGroup
        {
            get { return GetValue("ChownGroup", ""); }

            set { SetValue("ChownGroup", value); }
        }

        public int FirstDayOfWeek
        {
            get { return GetValueInt("FirstDayOfWeek", (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek); }

            set { SetValue("FirstDayOfWeek", value); }
        }

        public string CalendarWeekColumnHeader
        {
            get { return GetValue("CalendarWeekColumnHeader", "ddd M/D"); }

            set { SetValue("CalendarWeekColumnHeader", value); }
        }

        public MovieRuntimeFormatType MovieRuntimeFormat
        {
            get { return GetValueEnum("MovieRuntimeFormat", MovieRuntimeFormatType.HoursMinutes); }

            set { SetValue("MovieRuntimeFormat", value); }
        }

        public string ShortDateFormat
        {
            get { return GetValue("ShortDateFormat", "MMM D YYYY"); }

            set { SetValue("ShortDateFormat", value); }
        }

        public string LongDateFormat
        {
            get { return GetValue("LongDateFormat", "dddd, MMMM D YYYY"); }

            set { SetValue("LongDateFormat", value); }
        }

        public string TimeFormat
        {
            get { return GetValue("TimeFormat", "h(:mm)a"); }

            set { SetValue("TimeFormat", value); }
        }

        public bool ShowRelativeDates
        {
            get { return GetValueBoolean("ShowRelativeDates", true); }

            set { SetValue("ShowRelativeDates", value); }
        }

        public bool EnableColorImpairedMode
        {
            get { return GetValueBoolean("EnableColorImpairedMode", false); }

            set { SetValue("EnableColorImpairedMode", value); }
        }

        public int MovieInfoLanguage
        {
            get { return GetValueInt("MovieInfoLanguage", (int)Language.English); }

            set { SetValue("MovieInfoLanguage", value); }
        }

        public int UILanguage
        {
            get { return GetValueInt("UILanguage", (int)Language.English); }

            set { SetValue("UILanguage", value); }
        }

        public bool CleanupMetadataImages
        {
            get { return GetValueBoolean("CleanupMetadataImages", true); }

            set { SetValue("CleanupMetadataImages", value); }
        }

        public string PlexClientIdentifier => GetValue("PlexClientIdentifier", Guid.NewGuid().ToString(), true);

        public string RijndaelPassphrase => GetValue("RijndaelPassphrase", Guid.NewGuid().ToString(), true);

        public string HmacPassphrase => GetValue("HmacPassphrase", Guid.NewGuid().ToString(), true);

        public string RijndaelSalt => GetValue("RijndaelSalt", Guid.NewGuid().ToString(), true);

        public string HmacSalt => GetValue("HmacSalt", Guid.NewGuid().ToString(), true);

        public bool ProxyEnabled => GetValueBoolean("ProxyEnabled", false);

        public ProxyType ProxyType => GetValueEnum<ProxyType>("ProxyType", ProxyType.Http);

        public string ProxyHostname => GetValue("ProxyHostname", string.Empty);

        public int ProxyPort => GetValueInt("ProxyPort", 8080);

        public string ProxyUsername => GetValue("ProxyUsername", string.Empty);

        public string ProxyPassword => GetValue("ProxyPassword", string.Empty);

        public string ProxyBypassFilter => GetValue("ProxyBypassFilter", string.Empty);

        public bool ProxyBypassLocalAddresses => GetValueBoolean("ProxyBypassLocalAddresses", true);

        public string BackupFolder => GetValue("BackupFolder", "Backups");

        public int BackupInterval => GetValueInt("BackupInterval", 7);

        public int BackupRetention => GetValueInt("BackupRetention", 28);

        public CertificateValidationType CertificateValidation =>
            GetValueEnum("CertificateValidation", CertificateValidationType.Enabled);

        public string ApplicationUrl => GetValue("ApplicationUrl", string.Empty);

        public bool TrustCgnatIpAddresses
        {
            get { return GetValueBoolean("TrustCgnatIpAddresses", false); }
            set { SetValue("TrustCgnatIpAddresses", value); }
        }

        private string GetValue(string key)
        {
            return GetValue(key, string.Empty);
        }

        private bool GetValueBoolean(string key, bool defaultValue = false)
        {
            return Convert.ToBoolean(GetValue(key, defaultValue));
        }

        private int GetValueInt(string key, int defaultValue = 0)
        {
            return Convert.ToInt32(GetValue(key, defaultValue));
        }

        private T GetValueEnum<T>(string key, T defaultValue)
        {
            return (T)Enum.Parse(typeof(T), GetValue(key, defaultValue), true);
        }

        public string GetValue(string key, object defaultValue, bool persist = false)
        {
            key = key.ToLowerInvariant();
            Ensure.That(key, () => key).IsNotNullOrWhiteSpace();

            EnsureCache();

            if (_cache.TryGetValue(key, out var dbValue) && dbValue != null && !string.IsNullOrEmpty(dbValue))
            {
                return dbValue;
            }

            _logger.Trace("Using default config value for '{0}' defaultValue:'{1}'", key, defaultValue);

            if (persist)
            {
                SetValue(key, defaultValue.ToString());
            }

            return defaultValue.ToString();
        }

        private void SetValue(string key, bool value)
        {
            SetValue(key, value.ToString());
        }

        private void SetValue(string key, int value)
        {
            SetValue(key, value.ToString());
        }

        private void SetValue(string key, Enum value)
        {
            SetValue(key, value.ToString().ToLower());
        }

        private void SetValue(string key, string value)
        {
            key = key.ToLowerInvariant();

            _logger.Trace("Writing Setting to database. Key:'{0}' Value:'{1}'", key, value);
            _repository.Upsert(key, value);

            ClearCache();
        }

        private void EnsureCache()
        {
            lock (_cache)
            {
                if (!_cache.Any())
                {
                    var all = _repository.All();
                    _cache = all.ToDictionary(c => c.Key.ToLower(), c => c.Value);
                }
            }
        }

        private static void ClearCache()
        {
            lock (_cache)
            {
                _cache = new Dictionary<string, string>();
            }
        }
    }
}
