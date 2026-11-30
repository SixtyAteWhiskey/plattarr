using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Modules;
using NzbDrone.Core.RemotePathMappings;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.Download.Clients.Sabnzbd
{
    public partial class Sabnzbd : UsenetClientBase<SabnzbdSettings>, IHygieneFileClient, IHygieneCategoryClient
    {
        private readonly ISabnzbdProxy _proxy;

        public Sabnzbd(ISabnzbdProxy proxy,
                       IHttpClient httpClient,
                       IConfigService configService,
                       IDiskProvider diskProvider,
                       IRemotePathMappingService remotePathMappingService,
                       IValidateNzbs nzbValidationService,
                       Logger logger,
                       ILocalizationService localizationService)
            : base(httpClient, configService, diskProvider, remotePathMappingService, nzbValidationService, logger, localizationService)
        {
            _proxy = proxy;
        }

        // patch can be a number (releases) or 'x' (git)
        private static readonly Regex VersionRegex = new Regex(@"(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+|x)", RegexOptions.Compiled);

        protected override string AddFromNzbFile(RemoteRelease remoteRelease, string filename, byte[] fileContent)
        {
            var module = Settings.For(remoteRelease.Kind);
            var priority = remoteRelease.IsRecent ? module.RecentPriority : module.OlderPriority;

            var response = _proxy.DownloadNzb(fileContent, filename, module.Category, priority, Settings);

            if (response == null || response.Ids.Empty())
            {
                throw new DownloadClientRejectedReleaseException(remoteRelease.Release, "SABnzbd rejected the NZB for an unknown reason");
            }

            return response.Ids.First();
        }

        private IEnumerable<DownloadClientItem> GetQueue()
        {
            var sabQueue = _proxy.GetQueue(0, 0, Settings);
            var queueItems = new List<DownloadClientItem>();

            foreach (var sabQueueItem in sabQueue.Items)
            {
                if (sabQueueItem.Status == SabnzbdDownloadStatus.Deleted)
                {
                    continue;
                }

                var queueItem = new DownloadClientItem();
                queueItem.DownloadClientInfo = DownloadClientItemClientInfo.FromDownloadClient(this,
                    Settings.ForCategory(sabQueueItem.Category).ImportedCategory.IsNotNullOrWhiteSpace());
                queueItem.DownloadId = sabQueueItem.Id;
                queueItem.Category = sabQueueItem.Category;
                queueItem.Title = sabQueueItem.Title;
                queueItem.TotalSize = (long)(sabQueueItem.Size * 1024 * 1024);
                queueItem.RemainingSize = (long)(sabQueueItem.Sizeleft * 1024 * 1024);
                queueItem.RemainingTime = sabQueueItem.Timeleft;
                queueItem.CanBeRemoved = true;
                queueItem.CanMoveFiles = true;

                if ((sabQueue.Paused && sabQueueItem.Priority != SabnzbdPriority.Force) ||
                    sabQueueItem.Status == SabnzbdDownloadStatus.Paused)
                {
                    queueItem.Status = DownloadItemStatus.Paused;

                    queueItem.RemainingTime = null;
                }
                else if (sabQueueItem.Status == SabnzbdDownloadStatus.Queued ||
                         sabQueueItem.Status == SabnzbdDownloadStatus.Grabbing ||
                         sabQueueItem.Status == SabnzbdDownloadStatus.Propagating)
                {
                    queueItem.Status = DownloadItemStatus.Queued;
                }
                else
                {
                    queueItem.Status = DownloadItemStatus.Downloading;
                }

                if (queueItem.Title.StartsWith("ENCRYPTED /"))
                {
                    queueItem.Title = queueItem.Title.Substring(11);
                    queueItem.IsEncrypted = true;
                }

                queueItems.Add(queueItem);
            }

            return queueItems;
        }

        private IEnumerable<DownloadClientItem> GetHistory()
        {
            var sabHistory = _proxy.GetHistory(0, _configService.DownloadClientHistoryLimit, Settings);

            var historyItems = new List<DownloadClientItem>();

            foreach (var sabHistoryItem in sabHistory.Items)
            {
                if (sabHistoryItem.Status == SabnzbdDownloadStatus.Deleted)
                {
                    continue;
                }

                var historyItem = new DownloadClientItem
                {
                    DownloadClientInfo = DownloadClientItemClientInfo.FromDownloadClient(this,
                        Settings.ForCategory(sabHistoryItem.Category).ImportedCategory.IsNotNullOrWhiteSpace()),
                    DownloadId = sabHistoryItem.Id,
                    Category = sabHistoryItem.Category,
                    Title = sabHistoryItem.Title,

                    TotalSize = sabHistoryItem.Size,
                    RemainingSize = 0,
                    RemainingTime = TimeSpan.Zero,

                    CanBeRemoved = true,
                    CanMoveFiles = true
                };

                if (sabHistoryItem.Status == SabnzbdDownloadStatus.Failed)
                {
                    if (sabHistoryItem.FailMessage.IsNotNullOrWhiteSpace() &&
                        sabHistoryItem.FailMessage.Equals("Unpacking failed, write error or disk is full?", StringComparison.InvariantCultureIgnoreCase))
                    {
                        historyItem.Status = DownloadItemStatus.Warning;
                        historyItem.Message = _localizationService.GetLocalizedString("DownloadClientSabnzbdUnpackWarningMessage");
                    }
                    else
                    {
                        historyItem.Status = DownloadItemStatus.Failed;
                        historyItem.Message = _localizationService.GetLocalizedString("DownloadClientSabnzbdFailedMessage");
                    }
                }
                else if (sabHistoryItem.Status == SabnzbdDownloadStatus.Completed)
                {
                    historyItem.Status = DownloadItemStatus.Completed;
                }
                else
                {
                    // Verifying/Moving etc
                    historyItem.Status = DownloadItemStatus.Downloading;
                }

                var outputPath = _remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(sabHistoryItem.Storage));

                if (!outputPath.IsEmpty)
                {
                    historyItem.OutputPath = outputPath;

                    var parent = outputPath.Directory;
                    while (!parent.IsEmpty)
                    {
                        if (parent.FileName == sabHistoryItem.Title)
                        {
                            historyItem.OutputPath = parent;
                        }

                        parent = parent.Directory;
                    }
                }

                historyItems.Add(historyItem);
            }

            return historyItems;
        }

        public override string Name => "SABnzbd";

        public bool CanSkipHygieneFiles => true;
        public bool CanUseHygieneAllowlist => false;

        public List<string> GetHygieneFileNames(string downloadId)
        {
            return _proxy.GetJobFiles(downloadId, Settings).Select(file => file.Name).ToList();
        }

        public string SkipHygieneFiles(
            string downloadId,
            IReadOnlyCollection<string> blockedFiles,
            IReadOnlyCollection<string> allowedFiles)
        {
            if (string.IsNullOrWhiteSpace(downloadId) || blockedFiles?.Count < 1 || allowedFiles?.Count < 1 ||
                _proxy.GetJob(downloadId, Settings) == null)
            {
                return "unsupported";
            }

            var files = _proxy.GetJobFiles(downloadId, Settings);
            var blocked = new HashSet<string>(blockedFiles, StringComparer.Ordinal);
            var expected = new HashSet<string>(blockedFiles.Concat(allowedFiles), StringComparer.Ordinal);
            if (files.Count != expected.Count || blocked.Count != blockedFiles.Count ||
                files.Any(file => string.IsNullOrWhiteSpace(file.Name) || string.IsNullOrWhiteSpace(file.Id) ||
                                  !expected.Contains(file.Name)) ||
                expected.Any(name => files.Count(file => file.Name == name) != 1) ||
                files.Select(file => file.Id).Distinct(StringComparer.Ordinal).Count() != files.Count)
            {
                return "files-changed";
            }

            _proxy.RemoveJobFiles(
                downloadId,
                files.Where(file => blocked.Contains(file.Name)).Select(file => file.Id).ToList(),
                Settings);
            var after = _proxy.GetJobFiles(downloadId, Settings);
            return after != null && after.All(file => !blocked.Contains(file.Name)) &&
                   allowedFiles.All(name => after.Count(file => file.Name == name) == 1)
                ? "observed-skipped" : "unverified";
        }

        public string ChangeToPostImportCategory(string downloadId, MediaKind kind)
        {
            var module = Settings.For(kind);
            if (string.IsNullOrWhiteSpace(module.ImportedCategory) || module.ImportedCategory == module.Category)
            {
                return "unconfigured";
            }

            var job = _proxy.GetJob(downloadId, Settings);
            if (job == null)
            {
                return "not-found";
            }

            if (job.Category != module.ImportedCategory)
            {
                _proxy.ChangeJobCategory(downloadId, module.ImportedCategory, Settings);
            }

            return _proxy.GetJob(downloadId, Settings)?.Category == module.ImportedCategory
                ? "observed-category" : "unverified";
        }

        public override IEnumerable<DownloadClientItem> GetItems()
        {
            var monitored = Settings.MonitoredCategories();
            var defaultCategory = Settings.ForCategory(null).Category;

            foreach (var downloadClientItem in GetQueue().Concat(GetHistory()))
            {
                var category = downloadClientItem.Category;

                // With no category configured the client takes the default ("*") category.
                var isOurs = monitored.Any()
                    ? Settings.Monitors(category)
                    : category == defaultCategory || category == "*";

                if (isOurs)
                {
                    yield return downloadClientItem;
                }
            }
        }

        public override void RemoveItem(DownloadClientItem item, bool deleteData)
        {
            var queueClientItem = GetQueue().SingleOrDefault(v => v.DownloadId == item.DownloadId);

            if (queueClientItem == null)
            {
                if (deleteData && item.Status == DownloadItemStatus.Completed)
                {
                    DeleteItemData(item);
                }

                _proxy.RemoveFromHistory(item.DownloadId, deleteData, item.Status == DownloadItemStatus.Failed, Settings);
            }
            else
            {
                _proxy.RemoveFromQueue(item.DownloadId, deleteData, Settings);
            }
        }

        protected IEnumerable<SabnzbdCategory> GetCategories(SabnzbdConfig config)
        {
            var completeDir = new OsPath(config.Misc.complete_dir);

            if (!completeDir.IsRooted)
            {
                if (HasVersion(2, 0))
                {
                    var status = _proxy.GetFullStatus(Settings);
                    completeDir = new OsPath(status.CompleteDir);
                }
                else
                {
                    var queue = _proxy.GetQueue(0, 1, Settings);
                    var defaultRootFolder = new OsPath(queue.DefaultRootFolder);

                    completeDir = defaultRootFolder + completeDir;
                }
            }

            foreach (var category in config.Categories)
            {
                var relativeDir = new OsPath(category.Dir.TrimEnd('*'));

                category.FullPath = completeDir + relativeDir;

                yield return category;
            }
        }

        public override DownloadClientInfo GetStatus()
        {
            var config = _proxy.GetConfig(Settings);
            var categories = GetCategories(config).ToArray();

            var status = new DownloadClientInfo
            {
                IsLocalhost = Settings.Host == "127.0.0.1" || Settings.Host == "localhost"
            };

            var folders = new List<OsPath>();

            // One output folder per module category. A client-side sorting mode on any of them
            // is reported, as it breaks the import of that category.
            foreach (var module in Settings.ModuleCategories.Any() ? Settings.ModuleCategories : new List<ModuleCategorySettings> { new ModuleCategorySettings() })
            {
                var category = categories.FirstOrDefault(v => v.Name == module.Category) ??
                               categories.FirstOrDefault(v => v.Name == "*");

                if (category == null)
                {
                    continue;
                }

                if (status.SortingMode == null)
                {
                    if (config.Misc.enable_tv_sorting && ContainsCategory(config.Misc.tv_categories, module.Category))
                    {
                        status.SortingMode = "TV";
                    }
                    else if (config.Misc.enable_movie_sorting && ContainsCategory(config.Misc.movie_categories, module.Category))
                    {
                        status.SortingMode = "Movie";
                    }
                    else if (config.Misc.enable_date_sorting && ContainsCategory(config.Misc.date_categories, module.Category))
                    {
                        status.SortingMode = "Date";
                    }
                }

                var folder = _remotePathMappingService.RemapRemoteToLocal(Settings.Host, category.FullPath);

                if (!folders.Contains(folder))
                {
                    folders.Add(folder);
                }
            }

            if (folders.Any())
            {
                status.OutputRootFolders = folders;
            }

            status.RemovesCompletedDownloads = RemovesCompletedDownloads(config);

            return status;
        }

        protected override void Test(List<ValidationFailure> failures)
        {
            failures.AddIfNotNull(TestConnectionAndVersion());
            failures.AddIfNotNull(TestAuthentication());
            failures.AddIfNotNull(TestGlobalConfig());

            foreach (var module in Settings.ModuleCategories)
            {
                failures.AddIfNotNull(TestCategory(module));
            }
        }

        private bool HasVersion(int major, int minor, int patch = 0)
        {
            var rawVersion = _proxy.GetVersion(Settings);
            var version = ParseVersion(rawVersion);

            if (version == null)
            {
                return false;
            }

            if (version.Major > major)
            {
                return true;
            }
            else if (version.Major < major)
            {
                return false;
            }

            if (version.Minor > minor)
            {
                return true;
            }
            else if (version.Minor < minor)
            {
                return false;
            }

            if (version.Build > patch)
            {
                return true;
            }
            else if (version.Build < patch)
            {
                return false;
            }

            return true;
        }

        private Version ParseVersion(string version)
        {
            if (version.IsNullOrWhiteSpace())
            {
                return null;
            }

            var parsed = VersionRegex.Match(version);

            int major;
            int minor;
            int patch;

            if (parsed.Success)
            {
                major = Convert.ToInt32(parsed.Groups["major"].Value);
                minor = Convert.ToInt32(parsed.Groups["minor"].Value);
                patch = Convert.ToInt32(parsed.Groups["patch"].Value.Replace("x", "0"));
            }
            else
            {
                if (!version.Equals("develop", StringComparison.InvariantCultureIgnoreCase))
                {
                    return null;
                }

                major = 3;
                minor = 0;
                patch = 0;
            }

            return new Version(major, minor, patch);
        }

        private ValidationFailure TestConnectionAndVersion()
        {
            try
            {
                var rawVersion = _proxy.GetVersion(Settings);
                var version = ParseVersion(rawVersion);

                if (version == null)
                {
                    return new ValidationFailure("Version", _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationUnknownVersion", new Dictionary<string, object> { { "rawVersion", rawVersion ?? "" } }));
                }

                if (rawVersion.Equals("develop", StringComparison.InvariantCultureIgnoreCase))
                {
                    return new NzbDroneValidationFailure("Version", _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationDevelopVersion"))
                    {
                        IsWarning = true,
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationDevelopVersionDetail")
                    };
                }

                if (version.Major >= 1)
                {
                    return null;
                }

                if (version.Minor >= 7)
                {
                    return null;
                }

                return new ValidationFailure("Version",
                    _localizationService.GetLocalizedString("DownloadClientValidationErrorVersion",
                        new Dictionary<string, object>
                        {
                            { "clientName", Name }, { "requiredVersion", "0.7.0" }, { "reportedVersion", version }
                        }));
            }
            catch (Exception ex)
            {
                _logger.Error(ex, ex.Message);
                return new NzbDroneValidationFailure("Host", _localizationService.GetLocalizedString("DownloadClientValidationUnableToConnect", new Dictionary<string, object> { { "clientName", Name } }))
                       {
                           DetailedDescription = ex.Message
                       };
            }
        }

        private ValidationFailure TestAuthentication()
        {
            try
            {
                _proxy.GetConfig(Settings);
            }
            catch (Exception ex)
            {
                if (ex.Message.ContainsIgnoreCase("API Key Incorrect"))
                {
                    return new ValidationFailure("APIKey", _localizationService.GetLocalizedString("DownloadClientValidationApiKeyIncorrect"));
                }

                if (ex.Message.ContainsIgnoreCase("API Key Required"))
                {
                    return new ValidationFailure("APIKey", _localizationService.GetLocalizedString("DownloadClientValidationApiKeyRequired"));
                }

                throw;
            }

            return null;
        }

        private ValidationFailure TestGlobalConfig()
        {
            var config = _proxy.GetConfig(Settings);
            if (config.Misc.pre_check && !HasVersion(1, 1))
            {
                return new NzbDroneValidationFailure("", _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationCheckBeforeDownload"))
                {
                    InfoLink = _proxy.GetBaseUrl(Settings, "config/switches/"),
                    DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationCheckBeforeDownloadDetail")
                };
            }

            return null;
        }

        private ValidationFailure TestCategory(ModuleCategorySettings module)
        {
            var config = _proxy.GetConfig(Settings);
            var category = GetCategories(config).FirstOrDefault((SabnzbdCategory v) => v.Name == module.Category);

            if (category != null)
            {
                if (category.Dir.EndsWith("*"))
                {
                    return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableJobFolders"))
                    {
                        InfoLink = _proxy.GetBaseUrl(Settings, "config/categories/"),
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableJobFoldersDetail")
                    };
                }
            }
            else
            {
                if (!module.Category.IsNullOrWhiteSpace())
                {
                    return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientValidationCategoryMissing"))
                    {
                        InfoLink = _proxy.GetBaseUrl(Settings, "config/categories/"),
                        DetailedDescription = _localizationService.GetLocalizedString("DownloadClientValidationCategoryMissingDetail", new Dictionary<string, object> { { "clientName", Name } })
                    };
                }
            }

            // New in SABnzbd 4.1, but on older versions this will be empty and not apply
            if (config.Sorters.Any(s => s.is_active && ContainsCategory(s.sort_cats, module.Category)))
            {
                return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableTvSorting"))
                {
                    InfoLink = _proxy.GetBaseUrl(Settings, "config/sorting/"),
                    DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableTvSortingDetail")
                };
            }

            if (config.Misc.enable_tv_sorting && ContainsCategory(config.Misc.tv_categories, module.Category))
            {
                return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableTvSorting"))
                {
                    InfoLink = _proxy.GetBaseUrl(Settings, "config/sorting/"),
                    DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableTvSortingDetail")
                };
            }

            if (config.Misc.enable_movie_sorting && ContainsCategory(config.Misc.movie_categories, module.Category))
            {
                return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableMovieSorting"))
                {
                    InfoLink = _proxy.GetBaseUrl(Settings, "config/sorting/"),
                    DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableMovieSortingDetail")
                };
            }

            if (config.Misc.enable_date_sorting && ContainsCategory(config.Misc.date_categories, module.Category))
            {
                return new NzbDroneValidationFailure(ModuleCategoryFieldNames.Category(module.Kind), _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableDateSorting"))
                {
                    InfoLink = _proxy.GetBaseUrl(Settings, "config/sorting/"),
                    DetailedDescription = _localizationService.GetLocalizedString("DownloadClientSabnzbdValidationEnableDisableDateSortingDetail")
                };
            }

            return null;
        }

        private bool ContainsCategory(IEnumerable<string> categories, string category)
        {
            if (categories == null || categories.Empty())
            {
                return true;
            }

            if (category.IsNullOrWhiteSpace())
            {
                category = "Default";
            }

            return categories.Contains(category);
        }

        private bool RemovesCompletedDownloads(SabnzbdConfig config)
        {
            var retention = config.Misc.history_retention;
            var option = config.Misc.history_retention_option;
            var number = config.Misc.history_retention_number;

            switch (option)
            {
                case "all":
                    return false;
                case "number-archive":
                case "number-delete":
                    return true;
                case "days-archive":
                case "days-delete":
                    return number < 14;
                case "all-archive":
                case "all-delete":
                    return true;
            }

            // TODO: Remove these checks once support for SABnzbd < 4.3 is removed

            if (retention.IsNullOrWhiteSpace())
            {
                return false;
            }

            if (retention.EndsWith("d"))
            {
                int.TryParse(config.Misc.history_retention.AsSpan(0, config.Misc.history_retention.Length - 1),
                    out var daysRetention);
                return daysRetention < 14;
            }

            return retention != "0";
        }

        private bool ValidatePath(DownloadClientItem downloadClientItem)
        {
            var downloadItemOutputPath = downloadClientItem.OutputPath;

            if (downloadItemOutputPath.IsEmpty)
            {
                return false;
            }

            if ((OsInfo.IsWindows && !downloadItemOutputPath.IsWindowsPath) ||
                (OsInfo.IsNotWindows && !downloadItemOutputPath.IsUnixPath))
            {
                return false;
            }

            return true;
        }
    }
}
