using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download.Torrents;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Modules;
using NzbDrone.Core.RemotePathMappings;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.Download.Clients.QBittorrent
{
    public partial class QBittorrent : TorrentClientBase<QBittorrentSettings>, IReportDownloadRemovalEvidence, IHygieneFileClient, IHygieneCategoryClient, IDownloadClientConnectionStatus
    {
        private readonly IQBittorrentProxySelector _proxySelector;
        private readonly ICached<SeedingTimeCacheEntry> _seedingTimeCache;

        private class SeedingTimeCacheEntry
        {
            public DateTime LastFetched { get; set; }
            public long SeedingTime { get; set; }
        }

        public QBittorrent(IQBittorrentProxySelector proxySelector,
                           ITorrentFileInfoReader torrentFileInfoReader,
                           IHttpClient httpClient,
                           IConfigService configService,
                           IDiskProvider diskProvider,
                           IRemotePathMappingService remotePathMappingService,
                           ICacheManager cacheManager,
                           ILocalizationService localizationService,
                           IReleaseBlocklist blocklist,
                           Logger logger)
            : base(torrentFileInfoReader, httpClient, configService, diskProvider, remotePathMappingService, localizationService, blocklist, logger)
        {
            _proxySelector = proxySelector;

            _seedingTimeCache = cacheManager.GetCache<SeedingTimeCacheEntry>(GetType(), "seedingTime");
        }

        private IQBittorrentProxy Proxy => _proxySelector.GetProxy(Settings);
        private Version ProxyApiVersion => _proxySelector.GetApiVersion(Settings);
        public string GetConnectionStatus() => Proxy.GetConnectionStatus(Settings);
        public bool CanSkipHygieneFiles => ProxyApiVersion.Major >= 2;
        public bool CanUseHygieneAllowlist => true;

        public List<string> GetHygieneFileNames(string hash)
        {
            return Proxy.GetTorrentFiles(hash.ToLowerInvariant(), Settings).Select(file => file.Name).ToList();
        }

        public string SkipHygieneFiles(
            string hash,
            IReadOnlyCollection<string> blockedFiles,
            IReadOnlyCollection<string> allowedFiles)
        {
            if (ProxyApiVersion.Major < 2 || string.IsNullOrWhiteSpace(hash) ||
                blockedFiles == null || blockedFiles.Count == 0 || allowedFiles == null || allowedFiles.Count == 0)
            {
                return "unsupported";
            }

            var files = Proxy.GetTorrentFiles(hash.ToLowerInvariant(), Settings);
            var requested = new HashSet<string>(blockedFiles, StringComparer.Ordinal);
            var expected = new HashSet<string>(blockedFiles.Concat(allowedFiles), StringComparer.Ordinal);
            if (files == null || files.Count == 0 ||
                requested.Count != blockedFiles.Count || expected.Count != files.Count ||
                files.Any(file => !expected.Contains(file.Name)) ||
                expected.Any(name => files.Count(file => file.Name == name) != 1))
            {
                return "files-changed";
            }

            var ids = files.Select((file, position) => new { file, position })
                .Where(entry => requested.Contains(entry.file.Name) && entry.file.Priority != 0)
                .Select(entry => entry.file.Index ?? entry.position)
                .ToList();
            if (ids.Count > 0)
            {
                Proxy.SetTorrentFilePriority(hash.ToLowerInvariant(), ids, 0, Settings);
            }

            var after = Proxy.GetTorrentFiles(hash.ToLowerInvariant(), Settings);
            return after != null && requested.All(name => after.Count(file => file.Name == name && file.Priority == 0) == 1)
                ? "observed-skipped"
                : "unverified";
        }

        public string ChangeToPostImportCategory(string hash, MediaKind kind)
        {
            var module = Settings.For(kind);
            if (string.IsNullOrWhiteSpace(module.ImportedCategory) || module.ImportedCategory == module.Category)
            {
                return "unconfigured";
            }

            var torrent = Proxy.GetTorrents(null, Settings)
                .FirstOrDefault(item => string.Equals(item.Hash, hash, StringComparison.OrdinalIgnoreCase));
            if (torrent == null)
            {
                return "not-found";
            }

            if (torrent.Label != module.ImportedCategory)
            {
                Proxy.SetTorrentLabel(hash.ToLowerInvariant(), module.ImportedCategory, Settings);
            }

            return Proxy.GetTorrents(null, Settings)
                .Any(item => string.Equals(item.Hash, hash, StringComparison.OrdinalIgnoreCase) &&
                             item.Label == module.ImportedCategory)
                ? "observed-category"
                : "unverified";
        }

        // Change only the list; the owner's native enable switch is untouched.
        public string SyncExcludedFileNames(string fileNames)
        {
            if (ProxyApiVersion.Major < 2)
            {
                return "unsupported";
            }

            var existing = Proxy.GetConfig(Settings).ExcludedFileNames;
            if (existing == null)
            {
                return "unsupported";
            }

            if (string.Equals(existing, fileNames, StringComparison.Ordinal))
            {
                return "unchanged";
            }

            Proxy.SetExcludedFileNames(fileNames, Settings);
            return "request-returned";
        }

        public override void MarkItemAsImported(DownloadClientItem downloadClientItem)
        {
            var module = Settings.ForItem(downloadClientItem);

            // set post-import category
            if (module.ImportedCategory.IsNotNullOrWhiteSpace() &&
                module.ImportedCategory != module.Category)
            {
                try
                {
                    Proxy.SetTorrentLabel(downloadClientItem.DownloadId.ToLower(), module.ImportedCategory, Settings);
                }
                catch (DownloadClientException)
                {
                    _logger.Warn("Failed to set post-import torrent label \"{0}\" for {1} in qBittorrent. Does the label exist?",
                        module.ImportedCategory,
                        downloadClientItem.Title);
                }
            }
        }

        protected override string AddFromMagnetLink(RemoteRelease remoteRelease, string hash, string magnetLink)
        {
            if (!Proxy.GetConfig(Settings).DhtEnabled && !magnetLink.Contains("&tr="))
            {
                throw new NotSupportedException("Magnet Links without trackers not supported if DHT is disabled");
            }

            var module = Settings.For(remoteRelease.Kind);
            var setShareLimits = remoteRelease.SeedConfiguration != null && (remoteRelease.SeedConfiguration.Ratio.HasValue || remoteRelease.SeedConfiguration.SeedTime.HasValue);
            var addHasSetShareLimits = setShareLimits && ProxyApiVersion >= new Version(2, 8, 1);
            var isRecent = remoteRelease.IsRecent;
            var moveToTop = (isRecent && module.RecentPriority == (int)QBittorrentPriority.First) || (!isRecent && module.OlderPriority == (int)QBittorrentPriority.First);
            var forceStart = (QBittorrentState)Settings.InitialState == QBittorrentState.ForceStart;

            Proxy.AddTorrentFromUrl(magnetLink, module.Category, addHasSetShareLimits && setShareLimits ? remoteRelease.SeedConfiguration : null, Settings);

            if ((!addHasSetShareLimits && setShareLimits) || moveToTop || forceStart)
            {
                if (!WaitForTorrent(hash))
                {
                    return hash;
                }

                if (!addHasSetShareLimits && setShareLimits)
                {
                    try
                    {
                        Proxy.SetTorrentSeedingConfiguration(hash.ToLower(), remoteRelease.SeedConfiguration, Settings);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Failed to set the torrent seed criteria for {0}.", hash);
                    }
                }

                if (moveToTop)
                {
                    try
                    {
                        Proxy.MoveTorrentToTopInQueue(hash.ToLower(), Settings);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Failed to set the torrent priority for {0}.", hash);
                    }
                }

                if (forceStart)
                {
                    try
                    {
                        Proxy.SetForceStart(hash.ToLower(), true, Settings);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Failed to set ForceStart for {0}.", hash);
                    }
                }
            }

            return hash;
        }

        protected override string AddFromTorrentFile(RemoteRelease remoteRelease, string hash, string filename, byte[] fileContent)
        {
            var module = Settings.For(remoteRelease.Kind);
            var setShareLimits = remoteRelease.SeedConfiguration != null && (remoteRelease.SeedConfiguration.Ratio.HasValue || remoteRelease.SeedConfiguration.SeedTime.HasValue);
            var addHasSetShareLimits = setShareLimits && ProxyApiVersion >= new Version(2, 8, 1);
            var isRecent = remoteRelease.IsRecent;
            var moveToTop = (isRecent && module.RecentPriority == (int)QBittorrentPriority.First) || (!isRecent && module.OlderPriority == (int)QBittorrentPriority.First);
            var forceStart = (QBittorrentState)Settings.InitialState == QBittorrentState.ForceStart;

            Proxy.AddTorrentFromFile(filename, fileContent, module.Category, addHasSetShareLimits ? remoteRelease.SeedConfiguration : null, Settings);

            if ((!addHasSetShareLimits && setShareLimits) || moveToTop || forceStart)
            {
                if (!WaitForTorrent(hash))
                {
                    return hash;
                }

                if (!addHasSetShareLimits && setShareLimits)
                {
                    try
                    {
                        Proxy.SetTorrentSeedingConfiguration(hash.ToLower(), remoteRelease.SeedConfiguration, Settings);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Failed to set the torrent seed criteria for {0}.", hash);
                    }
                }

                if (moveToTop)
                {
                    try
                    {
                        Proxy.MoveTorrentToTopInQueue(hash.ToLower(), Settings);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Failed to set the torrent priority for {0}.", hash);
                    }
                }

                if (forceStart)
                {
                    try
                    {
                        Proxy.SetForceStart(hash.ToLower(), true, Settings);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, "Failed to set ForceStart for {0}.", hash);
                    }
                }
            }

            return hash;
        }

        protected bool WaitForTorrent(string hash)
        {
            var count = 10;

            while (count != 0)
            {
                try
                {
                    if (Proxy.IsTorrentLoaded(hash.ToLower(), Settings))
                    {
                        return true;
                    }
                }
                catch
                {
                }

                _logger.Trace("Torrent '{0}' not yet visible in qbit, waiting 100ms.", hash);
                System.Threading.Thread.Sleep(100);
                count--;
            }

            _logger.Warn("Failed to load torrent '{0}' within 500 ms, skipping additional parameters.", hash);
            return false;
        }

        public override string Name => "qBittorrent";

        // qBittorrent filters by one category per request, so each monitored category is a request.
        // With no category configured it takes every torrent, as it always did.
        private List<QBittorrentTorrent> GetMonitoredTorrents()
        {
            var categories = Settings.MonitoredCategories();

            if (categories.Empty())
            {
                return Proxy.GetTorrents(null, Settings);
            }

            return categories.SelectMany(c => Proxy.GetTorrents(c, Settings))
                             .GroupBy(t => t.Hash)
                             .Select(g => g.First())
                             .ToList();
        }

        public override IEnumerable<DownloadClientItem> GetItems()
        {
            var version = Proxy.GetApiVersion(Settings);
            var config = Proxy.GetConfig(Settings);
            var torrents = GetMonitoredTorrents();

            var networkUnavailable = false;
            try
            {
                networkUnavailable = Proxy.GetConnectionStatus(Settings) == "disconnected";
            }
            catch (Exception)
            {
                networkUnavailable = true;
                _logger.Debug("Unable to check qBittorrent connection status; holding Hygiene strikes and actions.");
            }

            // If the mode cannot be checked, slow cleanup waits rather than
            // treating an intentionally throttled client as unhealthy.
            var alternativeSpeedActive = true;
            try
            {
                alternativeSpeedActive = Proxy.IsAlternativeSpeedActive(Settings);
            }
            catch (Exception)
            {
                _logger.Debug("Unable to check qBittorrent alternate speed mode; holding slow Hygiene cleanup.");
            }

            var queueItems = new List<DownloadClientItem>();

            foreach (var torrent in torrents)
            {
                var category = torrent.Category.IsNotNullOrWhiteSpace() ? torrent.Category : torrent.Label;

                var item = new DownloadClientItem
                {
                    DownloadId = torrent.Hash.ToUpper(),
                    Category = category,
                    Tags = torrent.Tags,
                    Tracker = torrent.Tracker,
                    Title = torrent.Name,
                    TotalSize = torrent.Size,
                    DownloadRateBytesPerSecond = torrent.DownloadSpeed,
                    DownloadClientStalled = torrent.State == "stalledDL",
                    DownloadClientErrored = torrent.State is "error" or "missingFiles",
                    DownloadClientDownloadingMetadata = torrent.State is "metaDL" or "forcedMetaDL",
                    DownloadClientAlternateSpeedActive = alternativeSpeedActive,
                    DownloadClientNetworkUnavailable = networkUnavailable,
                    DownloadClientInfo = DownloadClientItemClientInfo.FromDownloadClient(this, Settings.ForCategory(category).ImportedCategory.IsNotNullOrWhiteSpace()),
                    RemainingSize = (long)(torrent.Size * (1.0 - torrent.Progress)),
                    RemainingTime = GetRemainingTime(torrent),
                    SeedRatio = torrent.Ratio
                };

                // Avoid removing torrents that haven't reached the global max ratio.
                // Removal also requires the torrent to be paused, in case a higher max ratio was set on the torrent itself (which is not exposed by the api).
                item.CanMoveFiles = item.CanBeRemoved =
                    item.DownloadClientInfo.RemoveCompletedDownloads &&
                    torrent.State is "pausedUP" or "stoppedUP" &&
                    HasReachedSeedLimit(torrent, config);

                switch (torrent.State)
                {
                    case "error": // some error occurred, applies to paused torrents, warning so failed download handling isn't triggered
                        item.Status = DownloadItemStatus.Warning;
                        item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStateError");
                        break;

                    case "stoppedDL": // torrent is stopped and has NOT finished downloading
                    case "pausedDL": // torrent is paused and has NOT finished downloading (qBittorrent < 5)
                        item.Status = DownloadItemStatus.Paused;
                        break;

                    case "queuedDL": // queuing is enabled and torrent is queued for download
                    case "checkingDL": // same as checkingUP, but torrent has NOT finished downloading
                    case "checkingUP": // torrent has finished downloading and is being checked. Set when `recheck torrent on completion` is enabled. In the event the check fails we shouldn't treat it as completed.
                    case "checkingResumeData": // torrent is checking resume data on load
                        item.Status = DownloadItemStatus.Queued;
                        break;

                    case "pausedUP": // torrent is paused and has finished downloading (qBittorent < 5)
                    case "stoppedUP": // torrent is stopped and has finished downloading
                    case "uploading": // torrent is being seeded and data is being transferred
                    case "stalledUP": // torrent is being seeded, but no connection were made
                    case "queuedUP": // queuing is enabled and torrent is queued for upload
                    case "forcedUP": // torrent has finished downloading and is being forcibly seeded
                        item.Status = DownloadItemStatus.Completed;
                        item.RemainingTime = TimeSpan.Zero; // qBittorrent sends eta=8640000 for completed torrents
                        break;

                    case "stalledDL": // torrent is being downloaded, but no connection were made
                        item.Status = DownloadItemStatus.Warning;
                        item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStateStalled");
                        break;

                    case "missingFiles": // torrent is missing files
                        item.Status = DownloadItemStatus.Warning;
                        item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStateMissingFiles");
                        break;

                    case "metaDL": // torrent magnet is being downloaded
                    case "forcedMetaDL": // torrent metadata is being forcibly downloaded
                        if (config.DhtEnabled)
                        {
                            item.Status = DownloadItemStatus.Queued;
                            item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStateMetadata");
                        }
                        else
                        {
                            item.Status = DownloadItemStatus.Warning;
                            item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStateDhtDisabled");
                        }

                        break;

                    case "forcedDL": // torrent is being downloaded, and was forced started
                    case "moving": // torrent is being moved from a folder
                    case "downloading": // torrent is being downloaded and data is being transferred
                        item.Status = DownloadItemStatus.Downloading;
                        break;

                    default: // new status in API? default to downloading
                        item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStateUnknown", new Dictionary<string, object> { { "state", torrent.State } });
                        _logger.Info($"Unknown download state: {torrent.State}");
                        item.Status = DownloadItemStatus.Downloading;
                        break;
                }

                if (version >= new Version("2.6.1") && item.Status == DownloadItemStatus.Completed)
                {
                    if (torrent.ContentPath != torrent.SavePath)
                    {
                        item.OutputPath = _remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(torrent.ContentPath));
                    }
                    else
                    {
                        item.Status = DownloadItemStatus.Warning;
                        item.Message = _localizationService.GetLocalizedString("DownloadClientQbittorrentTorrentStatePathError");
                    }
                }

                queueItems.Add(item);
            }

            return queueItems;
        }

        public override void RemoveItem(DownloadClientItem item, bool deleteData)
        {
            Proxy.RemoveTorrent(item.DownloadId.ToLower(), deleteData, Settings);
        }

        public DownloadRemovalEvidence RemoveItemWithEvidence(DownloadClientItem item, bool deleteData)
        {
            var hash = item.DownloadId.ToLowerInvariant();
            QBittorrentTorrent torrent = null;
            OsPath sourcePath = default;
            bool? sourceExisted = null;

            // Diagnostic reads must never prevent an otherwise valid removal.
            try
            {
                torrent = Proxy.GetTorrents(null, Settings)
                    .FirstOrDefault(x => string.Equals(x.Hash, hash, StringComparison.OrdinalIgnoreCase));

                if (deleteData && torrent?.ContentPath.IsNotNullOrWhiteSpace() == true &&
                    torrent.SavePath.IsNotNullOrWhiteSpace())
                {
                    var remotePath = new OsPath(torrent.ContentPath);
                    var savePath = new OsPath(torrent.SavePath);
                    if (remotePath.IsRooted && savePath.IsRooted &&
                        savePath.Contains(remotePath) && !remotePath.Equals(savePath, true))
                    {
                        sourcePath = _remotePathMappingService.RemapRemoteToLocal(Settings.Host, remotePath);
                        if (sourcePath.IsRooted)
                        {
                            sourceExisted = _diskProvider.FileExists(sourcePath.FullPath) ||
                                            _diskProvider.FolderExists(sourcePath.FullPath);
                        }
                    }
                }
            }
            catch
            {
                // The client request below still determines removal success.
            }

            Proxy.RemoveTorrent(hash, deleteData, Settings);

            var evidence = new DownloadRemovalEvidence
            {
                ClientStatus = "unverified",
                SourceStatus = deleteData ? "unverified" : "not-requested"
            };

            try
            {
                var stillListed = Proxy.GetTorrents(null, Settings)
                    .Any(x => string.Equals(x.Hash, hash, StringComparison.OrdinalIgnoreCase));
                evidence.ClientStatus = stillListed ? "still-listed" : torrent == null ? "unverified" : "observed-absent";
            }
            catch
            {
                // A post-request query failure cannot establish client state.
            }

            if (deleteData && sourceExisted == true)
            {
                try
                {
                    evidence.SourceStatus = _diskProvider.FileExists(sourcePath.FullPath) ||
                                            _diskProvider.FolderExists(sourcePath.FullPath)
                        ? "observed-present"
                        : "observed-absent";
                }
                catch
                {
                    // An inaccessible path cannot establish deletion.
                }
            }

            return evidence;
        }

        public override DownloadClientItem GetImportItem(DownloadClientItem item, DownloadClientItem previousImportAttempt)
        {
            // On API version >= 2.6.1 this is already set correctly
            if (!item.OutputPath.IsEmpty)
            {
                return item;
            }

            var files = Proxy.GetTorrentFiles(item.DownloadId.ToLower(), Settings);
            if (!files.Any())
            {
                _logger.Debug($"No files found for torrent {item.Title} in qBittorrent");
                return item;
            }

            var properties = Proxy.GetTorrentProperties(item.DownloadId.ToLower(), Settings);
            var savePath = new OsPath(properties.SavePath);

            var result = item.Clone();

            // get the first subdirectory - QBittorrent returns `/` path separators even on windows...
            var relativePath = new OsPath(files[0].Name);
            while (!relativePath.Directory.IsEmpty)
            {
                relativePath = relativePath.Directory;
            }

            var outputPath = savePath + relativePath.FileName;

            result.OutputPath = _remotePathMappingService.RemapRemoteToLocal(Settings.Host, outputPath);

            return result;
        }

        public override DownloadClientInfo GetStatus()
        {
            var version = Proxy.GetApiVersion(Settings);
            var config = Proxy.GetConfig(Settings);

            var defaultDir = new OsPath(config.SavePath);
            var categories = Settings.MonitoredCategories();
            var labels = categories.Any() && version >= Version.Parse("2.0") ? Proxy.GetLabels(Settings) : null;

            // One output folder per category: a category can have its own save path.
            var destDirs = categories.Select(c => GetCategoryDestination(defaultDir, labels, c)).Distinct().ToList();

            if (destDirs.Empty())
            {
                destDirs.Add(defaultDir);
            }

            return new DownloadClientInfo
            {
                IsLocalhost = Settings.Host == "127.0.0.1" || Settings.Host == "localhost",
                OutputRootFolders = destDirs.Select(d => _remotePathMappingService.RemapRemoteToLocal(Settings.Host, d)).ToList(),
                RemovesCompletedDownloads = RemovesCompletedDownloads(config)
            };
        }

        private OsPath GetCategoryDestination(OsPath defaultDir, Dictionary<string, QBittorrentLabel> labels, string category)
        {
            if (labels != null && labels.TryGetValue(category, out var label) && label.SavePath.IsNotNullOrWhiteSpace())
            {
                var savePath = label.SavePath;

                if (savePath.StartsWith("//"))
                {
                    _logger.Trace("Replacing double forward slashes in path '{0}'. If this is not meant to be a Windows UNC path fix the 'Save Path' in qBittorrent's {1} category", savePath, category);
                    savePath = savePath.Replace('/', '\\');
                }

                var labelDir = new OsPath(savePath);

                return labelDir.IsRooted ? labelDir : defaultDir + labelDir;
            }

            return defaultDir;
        }

        private bool RemovesCompletedDownloads(QBittorrentPreferences config)
        {
            var minimumRetention = 60 * 24 * 14; // 14 days in minutes
            return (config.MaxRatioEnabled || (config.MaxSeedingTimeEnabled && config.MaxSeedingTime < minimumRetention)) && (config.MaxRatioAction == QBittorrentMaxRatioAction.Remove || config.MaxRatioAction == QBittorrentMaxRatioAction.DeleteFiles);
        }

        protected override void Test(List<ValidationFailure> failures)
        {
            failures.AddIfNotNull(TestConnection());
            if (failures.HasErrors())
            {
                return;
            }

            failures.AddIfNotNull(TestCategory());
            failures.AddIfNotNull(TestPrioritySupport());
            failures.AddIfNotNull(TestGetTorrents());
        }

        private ValidationFailure TestConnection()
        {
            try
            {
                var version = _proxySelector.GetProxy(Settings, true).GetApiVersion(Settings);
                if (version < Version.Parse("1.5"))
                {
                    // API version 5 introduced the "save_path" property in /query/torrents
                    return new NzbDroneValidationFailure("Host", _localizationService.GetLocalizedString("DownloadClientValidationErrorVersion",
                            new Dictionary<string, object>
                            {
                                { "clientName", Name }, { "requiredVersion", "3.2.4" }, { "reportedVersion", version }
                            }));
                }
                else if (version < Version.Parse("1.6"))
                {
                    // API version 6 introduced support for labels
                    var withCategory = Settings.ModuleCategories.FirstOrDefault(c => c.Category.IsNotNullOrWhiteSpace());

                    if (withCategory != null)
                    {
                        return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(withCategory.Kind), _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryUnsupported"))
                        {
                            DetailedDescription = _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryUnsupportedDetail")
                        };
                    }
                }
                else if (Settings.ModuleCategories.FirstOrDefault(c => c.Category.IsNullOrWhiteSpace()) is { } withoutCategory)
                {
                    // warn if labels are supported, but category is not provided
                    return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(withoutCategory.Kind), _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryRecommended"))
                    {
                        IsWarning = true,
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryRecommendedDetail")
                    };
                }

                // Complain if qBittorrent is configured to remove torrents on max ratio
                var config = Proxy.GetConfig(Settings);
                if (RemovesCompletedDownloads(config))
                {
                    return new NzbDroneValidationFailure(string.Empty, _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationRemovesAtRatioLimit"))
                    {
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationRemovesAtRatioLimitDetail")
                    };
                }
            }
            catch (DownloadClientAuthenticationException ex)
            {
                _logger.Error(ex, ex.Message);

                return new NzbDroneValidationFailure(Settings.ApiKey.IsNotNullOrWhiteSpace() ? "ApiKey" : "Username", _localizationService.GetLocalizedString("DownloadClientValidationAuthenticationFailure"))
                {
                    DetailedDescription = _localizationService.GetLocalizedString("DownloadClientValidationAuthenticationFailureDetail", new Dictionary<string, object> { { "clientName", Name } })
                };
            }
            catch (WebException ex)
            {
                _logger.Error(ex, "Unable to connect to qBittorrent");
                if (ex.Status == WebExceptionStatus.ConnectFailure)
                {
                    return new NzbDroneValidationFailure("Host", _localizationService.GetLocalizedString("DownloadClientValidationUnableToConnect", new Dictionary<string, object> { { "clientName", Name } }))
                    {
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientValidationUnableToConnectDetail")
                    };
                }

                return new NzbDroneValidationFailure(string.Empty, _localizationService.GetLocalizedString("DownloadClientValidationUnknownException", new Dictionary<string, object> { { "exception", ex.Message } }));
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Unable to test qBittorrent");

                return new NzbDroneValidationFailure("Host", _localizationService.GetLocalizedString("DownloadClientValidationUnableToConnect", new Dictionary<string, object> { { "clientName", Name } }))
                {
                    DetailedDescription = ex.Message
                };
            }

            return null;
        }

        private ValidationFailure TestCategory()
        {
            if (Settings.ModuleCategories.All(c => c.Category.IsNullOrWhiteSpace() && c.ImportedCategory.IsNullOrWhiteSpace()))
            {
                return null;
            }

            // api v1 doesn't need to check/add categories as it's done on set
            var version = _proxySelector.GetProxy(Settings, true).GetApiVersion(Settings);
            if (version < Version.Parse("2.0"))
            {
                return null;
            }

            var labels = Proxy.GetLabels(Settings);

            foreach (var module in Settings.ModuleCategories)
            {
                if (module.Category.IsNotNullOrWhiteSpace() && !labels.ContainsKey(module.Category))
                {
                    Proxy.AddLabel(module.Category, Settings);
                    labels = Proxy.GetLabels(Settings);

                    if (!labels.ContainsKey(module.Category))
                    {
                        return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryAddFailure"))
                        {
                            DetailedDescription = _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryAddFailureDetail")
                        };
                    }
                }

                if (module.ImportedCategory.IsNotNullOrWhiteSpace() && !labels.ContainsKey(module.ImportedCategory))
                {
                    Proxy.AddLabel(module.ImportedCategory, Settings);
                    labels = Proxy.GetLabels(Settings);

                    if (!labels.ContainsKey(module.ImportedCategory))
                    {
                        return new NzbDroneValidationFailure(ModuleCategoryFieldNames.ImportedCategory(module.Kind), _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryAddFailure"))
                        {
                            DetailedDescription = _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationCategoryAddFailureDetail")
                        };
                    }
                }
            }

            return null;
        }

        private ValidationFailure TestPrioritySupport()
        {
            var modules = Settings.ModuleCategories.Where(c => c.RecentPriority != (int)QBittorrentPriority.Last || c.OlderPriority != (int)QBittorrentPriority.Last).ToList();

            if (modules.Empty())
            {
                return null;
            }

            try
            {
                var config = Proxy.GetConfig(Settings);

                if (!config.QueueingEnabled)
                {
                    var module = modules.First();
                    var field = module.RecentPriority != (int)QBittorrentPriority.Last
                        ? ModuleCategoryFieldNames.RecentPriority(module.Kind)
                        : ModuleCategoryFieldNames.OlderPriority(module.Kind);

                    return new NzbDroneValidationFailure(field, _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationQueueingNotEnabled"))
                    {
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientQbittorrentValidationQueueingNotEnabledDetail")
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to test qBittorrent");
                return new NzbDroneValidationFailure(string.Empty, _localizationService.GetLocalizedString("DownloadClientValidationUnknownException", new Dictionary<string, object> { { "exception", ex.Message } }));
            }

            return null;
        }

        private ValidationFailure TestGetTorrents()
        {
            try
            {
                Proxy.GetTorrents(null, Settings);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to get torrents");
                return new NzbDroneValidationFailure(string.Empty, _localizationService.GetLocalizedString("DownloadClientValidationTestTorrents", new Dictionary<string, object> { { "exceptionMessage", ex.Message } }));
            }

            return null;
        }

        protected TimeSpan? GetRemainingTime(QBittorrentTorrent torrent)
        {
            if (torrent.Eta < 0 || torrent.Eta > 365 * 24 * 3600)
            {
                return null;
            }

            // qBittorrent sends eta=8640000 if unknown such as queued
            if (torrent.Eta == 8640000)
            {
                return null;
            }

            return TimeSpan.FromSeconds((int)torrent.Eta);
        }

        protected bool HasReachedSeedLimit(QBittorrentTorrent torrent, QBittorrentPreferences config)
        {
            if (torrent.RatioLimit >= 0)
            {
                if (torrent.RatioLimit - torrent.Ratio <= 0.001f)
                {
                    return true;
                }
            }
            else if (torrent.RatioLimit == -2 && config.MaxRatioEnabled)
            {
                if (config.MaxRatio - torrent.Ratio <= 0.001f)
                {
                    return true;
                }
            }

            if (HasReachedSeedingTimeLimit(torrent, config) || HasReachedInactiveSeedingTimeLimit(torrent, config))
            {
                return true;
            }

            return false;
        }

        protected bool HasReachedSeedingTimeLimit(QBittorrentTorrent torrent, QBittorrentPreferences config)
        {
            long seedingTimeLimit;

            if (torrent.SeedingTimeLimit >= 0)
            {
                seedingTimeLimit = torrent.SeedingTimeLimit * 60;
            }
            else if (torrent.SeedingTimeLimit == -2 && config.MaxSeedingTimeEnabled)
            {
                seedingTimeLimit = config.MaxSeedingTime * 60;
            }
            else
            {
                return false;
            }

            if (torrent.SeedingTime.HasValue)
            {
                // SeedingTime can't be available here, but use it if the api starts to provide it.
                return torrent.SeedingTime.Value >= seedingTimeLimit;
            }

            var cacheKey = Settings.Host + Settings.Port + torrent.Hash;
            var cacheSeedingTime = _seedingTimeCache.Find(cacheKey);

            if (cacheSeedingTime != null)
            {
                var togo = seedingTimeLimit - cacheSeedingTime.SeedingTime;
                var elapsed = (DateTime.UtcNow - cacheSeedingTime.LastFetched).TotalSeconds;

                if (togo <= 0)
                {
                    // Already reached the limit, keep the cache alive
                    _seedingTimeCache.Set(cacheKey, cacheSeedingTime, TimeSpan.FromMinutes(5));
                    return true;
                }
                else if (togo > elapsed)
                {
                    // SeedingTime cannot have reached the required value since the last check, preserve the cache
                    _seedingTimeCache.Set(cacheKey, cacheSeedingTime, TimeSpan.FromMinutes(5));
                    return false;
                }
            }

            FetchTorrentDetails(torrent);
            if (!torrent.SeedingTime.HasValue)
            {
                return false;
            }

            cacheSeedingTime = new SeedingTimeCacheEntry
            {
                LastFetched = DateTime.UtcNow,
                SeedingTime = torrent.SeedingTime.Value
            };

            _seedingTimeCache.Set(cacheKey, cacheSeedingTime, TimeSpan.FromMinutes(5));

            if (cacheSeedingTime.SeedingTime >= seedingTimeLimit)
            {
                // Reached the limit, keep the cache alive
                return true;
            }

            return false;
        }

        protected bool HasReachedInactiveSeedingTimeLimit(QBittorrentTorrent torrent, QBittorrentPreferences config)
        {
            long inactiveSeedingTimeLimit;

            if (torrent.InactiveSeedingTimeLimit >= 0)
            {
                inactiveSeedingTimeLimit = torrent.InactiveSeedingTimeLimit * 60;
            }
            else if (torrent.InactiveSeedingTimeLimit == -2 && config.MaxInactiveSeedingTimeEnabled)
            {
                inactiveSeedingTimeLimit = config.MaxInactiveSeedingTime * 60;
            }
            else
            {
                return false;
            }

            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() - torrent.LastActivity > inactiveSeedingTimeLimit;
        }

        protected void FetchTorrentDetails(QBittorrentTorrent torrent)
        {
            var torrentProperties = Proxy.GetTorrentProperties(torrent.Hash, Settings);

            torrent.SeedingTime = torrentProperties.SeedingTime;
        }
    }
}
