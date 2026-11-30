using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Crypto;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Queue
{
    public interface IQueueService
    {
        List<Queue> GetQueue();
        Queue Find(int id);
        void Remove(int id);
    }

    public class QueueService : IQueueService, IHandle<TrackedDownloadRefreshedEvent>
    {
        private readonly IEventAggregator _eventAggregator;
        private readonly NzbDrone.Core.Hygiene.IHygieneQueueStrikeService _hygieneQueueStrikeService;
        private readonly NzbDrone.Core.Hygiene.IHygieneQueueActionService _hygieneQueueActionService;
        private readonly NzbDrone.Core.Hygiene.IHygieneImportRescueService _hygieneImportRescueService;
        private readonly NzbDrone.Core.Hygiene.IHygieneConnectivityService _connectivity;
        private readonly NzbDrone.Core.Hygiene.IHygieneQueueMetadataService _hygieneMetadata;
        private readonly NzbDrone.Core.Hygiene.IHygieneScheduleService _hygieneSchedules;
        private readonly Logger _logger;
        private static List<Queue> _queue = new();

        public QueueService(
            IEventAggregator eventAggregator,
            NzbDrone.Core.Hygiene.IHygieneQueueStrikeService hygieneQueueStrikeService,
            NzbDrone.Core.Hygiene.IHygieneQueueActionService hygieneQueueActionService,
            NzbDrone.Core.Hygiene.IHygieneImportRescueService hygieneImportRescueService,
            NzbDrone.Core.Hygiene.IHygieneConnectivityService connectivity,
            NzbDrone.Core.Hygiene.IHygieneQueueMetadataService hygieneMetadata,
            NzbDrone.Core.Hygiene.IHygieneScheduleService hygieneSchedules,
            Logger logger)
        {
            _eventAggregator = eventAggregator;
            _hygieneQueueStrikeService = hygieneQueueStrikeService;
            _hygieneQueueActionService = hygieneQueueActionService;
            _hygieneImportRescueService = hygieneImportRescueService;
            _logger = logger;
            _connectivity = connectivity;
            _hygieneMetadata = hygieneMetadata;
            _hygieneSchedules = hygieneSchedules;
        }

        public List<Queue> GetQueue()
        {
            return _queue;
        }

        public Queue Find(int id)
        {
            return _queue.SingleOrDefault(q => q.Id == id);
        }

        public void Remove(int id)
        {
            _queue.Remove(Find(id));
        }

        private Queue MapQueue(TrackedDownload trackedDownload)
        {
            var remoteRelease = trackedDownload.RemoteRelease;

            var queue = new Queue
            {
                Languages = remoteRelease?.Languages ?? new List<Language> { Language.Unknown },
                Quality = remoteRelease?.Quality ?? new QualityModel(Quality.Unknown),
                Title = trackedDownload.DownloadItem.Title,
                Size = trackedDownload.DownloadItem.TotalSize,
                SizeLeft = trackedDownload.DownloadItem.RemainingSize,
                DownloadRateBytesPerSecond = trackedDownload.DownloadItem.DownloadRateBytesPerSecond,
                DownloadClientStalled = trackedDownload.DownloadItem.DownloadClientStalled,
                DownloadClientDownloadingMetadata = trackedDownload.DownloadItem.DownloadClientDownloadingMetadata,
                DownloadClientAlternateSpeedActive = trackedDownload.DownloadItem.DownloadClientAlternateSpeedActive,
                DownloadClientNetworkUnavailable = trackedDownload.DownloadItem.DownloadClientNetworkUnavailable,
                DownloadClientErrored = trackedDownload.DownloadItem.DownloadClientErrored,
                DownloadClientCanBeRemoved = trackedDownload.DownloadItem.CanBeRemoved,
                TimeLeft = trackedDownload.DownloadItem.RemainingTime,
                Status = Enum.TryParse(trackedDownload.DownloadItem.Status.ToString(), out QueueStatus outValue) ? outValue : QueueStatus.Unknown,
                TrackedDownloadStatus = trackedDownload.Status,
                TrackedDownloadState = trackedDownload.State,
                StatusMessages = trackedDownload.StatusMessages.ToList(),
                ErrorMessage = trackedDownload.DownloadItem.Message,
                Kind = trackedDownload.Kind,
                RemoteRelease = remoteRelease,
                DownloadId = trackedDownload.DownloadItem.DownloadId,
                DownloadCategory = trackedDownload.DownloadItem.Category,
                DownloadTags = trackedDownload.DownloadItem.Tags,
                DownloadTracker = trackedDownload.DownloadItem.Tracker,
                Protocol = trackedDownload.Protocol,
                DownloadClient = trackedDownload.DownloadItem.DownloadClientInfo.Name,
                DownloadClientId = trackedDownload.DownloadClient,
                Indexer = trackedDownload.Indexer,
                OutputPath = trackedDownload.DownloadItem.OutputPath.ToString(),
                Added = trackedDownload.Added,
                DownloadClientHasPostImportCategory = trackedDownload.DownloadItem.DownloadClientInfo.HasPostImportCategory
            };

            queue.Id = HashConverter.GetHashInt31($"trackedDownload-{trackedDownload.DownloadClient}-{trackedDownload.DownloadItem.DownloadId}");

            if (queue.TimeLeft.HasValue)
            {
                queue.EstimatedCompletionTime = DateTime.UtcNow.Add(queue.TimeLeft.Value);
            }

            return queue;
        }

        public void Handle(TrackedDownloadRefreshedEvent message)
        {
            _queue = message.TrackedDownloads
                .Where(t => t.IsTrackable)
                .OrderBy(c => c.DownloadItem.RemainingTime)
                .Select(MapQueue)
                .ToList();

            var hygieneFailed = false;
            try
            {
                _hygieneMetadata.Populate(_queue);
                var unavailable = _connectivity.IsUnavailable();
                _queue.ForEach(item => item.HygieneInternetUnavailable = unavailable);
                var customQueue = _hygieneSchedules.IsCustom("queue");
                var customContent = _hygieneSchedules.IsCustom("content");
                var runQueue = !customQueue || (message.ProcessingComplete && _hygieneSchedules.TryAcquire("queue", DateTime.UtcNow));
                var runContent = !customContent || (message.ProcessingComplete && _hygieneSchedules.TryAcquire("content", DateTime.UtcNow));

                // The refresh before import processing can temporarily turn an
                // import-blocked item into import-pending. Wait for the processed
                // snapshot before clearing its strikes.
                var observed = message.ProcessingComplete ? _queue : _queue.Where(item =>
                    item.TrackedDownloadState is not (TrackedDownloadState.ImportPending or TrackedDownloadState.Importing));
                if (runQueue && message.ProcessingComplete && !unavailable)
                {
                    _hygieneImportRescueService.Process(_queue);
                }

                if (runQueue)
                {
                    _hygieneQueueStrikeService.Observe(observed);
                }

                // Let the processed snapshot run rescue before cleanup can act on
                // an import block carried over from an earlier refresh.
                var actionable = message.ProcessingComplete ? _queue :
                    _queue.Where(item => item.TrackedDownloadState != TrackedDownloadState.ImportBlocked).ToList();
                if (customQueue || customContent)
                {
                    _hygieneQueueActionService.ProcessScheduled(actionable, runQueue, runContent);
                }
                else
                {
                    _hygieneQueueActionService.Process(actionable);
                }
            }
            catch (Exception ex)
            {
                hygieneFailed = true;
                _logger.Warn(ex, "Unable to update Hygiene queue strikes");
            }

            if (message.ProcessingComplete)
            {
                _eventAggregator.PublishEvent(new NzbDrone.Core.Hygiene.HygieneQueueRunEvent { Failed = hygieneFailed });
            }

            _eventAggregator.PublishEvent(new QueueUpdatedEvent());
        }
    }
}
