using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Queue;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Hygiene
{
    public static class HygieneDownloadIdentity
    {
        public static bool HasContent(RemoteRelease release) => release?.Parent?.Id > 0 &&
            release.ItemIds is { Count: > 0 } && release.ItemIds.All(id => id > 0);

        public static QueueItem WithCurrentClientState(QueueItem original, DownloadClientItem fresh)
        {
            var item = original.Snapshot();
            item.DownloadCategory = fresh.Category;
            item.DownloadTags = fresh.Tags;
            item.DownloadTracker = fresh.Tracker;
            item.DownloadRateBytesPerSecond = fresh.DownloadRateBytesPerSecond;
            item.DownloadClientStalled = fresh.DownloadClientStalled;
            item.DownloadClientDownloadingMetadata = fresh.DownloadClientDownloadingMetadata;
            item.DownloadClientAlternateSpeedActive = fresh.DownloadClientAlternateSpeedActive;
            item.DownloadClientNetworkUnavailable = fresh.DownloadClientNetworkUnavailable;
            item.DownloadClientErrored = fresh.DownloadClientErrored;
            item.DownloadClientCanBeRemoved = fresh.CanBeRemoved;
            item.Size = fresh.TotalSize;
            item.SizeLeft = fresh.RemainingSize;
            item.Status = Enum.TryParse(fresh.Status.ToString(), out QueueStatus status) ? status : QueueStatus.Unknown;
            if (item.TrackedDownloadStatus == TrackedDownloadStatus.Error && fresh.Status != DownloadItemStatus.Failed && !fresh.DownloadClientErrored)
            {
                item.TrackedDownloadStatus = TrackedDownloadStatus.Ok;
            }

            return item;
        }

        public static IndexerPrivacy? Privacy(QueueItem item) => item.RemoteRelease?.Release?.IndexerPrivacy ??
            (item.HygieneIsPrivate.HasValue ? item.HygieneIsPrivate.Value ? IndexerPrivacy.Private : IndexerPrivacy.Public : null);
    }

    public interface IHygieneQueueMetadataService
    {
        void Populate(IReadOnlyCollection<QueueItem> queue);
    }

    public class HygieneQueueMetadataService : IHygieneQueueMetadataService
    {
        private readonly IConfigService _config;
        private readonly IProvideDownloadClient _clients;

        public HygieneQueueMetadataService(IConfigService config, IProvideDownloadClient clients)
        {
            _config = config;
            _clients = clients;
        }

        public void Populate(IReadOnlyCollection<QueueItem> queue)
        {
            if (!_config.HygieneProcessUnmappedQueueEnabled && !_config.HygieneProcessUnmappedContentEnabled)
            {
                return;
            }

            foreach (var group in queue.Where(item => item.Protocol == DownloadProtocol.Torrent &&
                         !HygieneDownloadIdentity.HasContent(item.RemoteRelease)).GroupBy(item => item.DownloadClientId))
            {
                try
                {
                    if (_clients.Get(group.Key) is not IHygieneInventoryClient client)
                    {
                        continue;
                    }

                    var inventory = client.GetHygieneTransfers();
                    foreach (var item in group)
                    {
                        // Duplicate identities or an incomplete response cannot establish privacy.
                        item.HygieneIsPrivate = inventory?.SingleOrDefault(transfer =>
                            string.Equals(transfer.DownloadId, item.DownloadId, StringComparison.OrdinalIgnoreCase))?.IsPrivate;
                    }
                }
                catch (Exception)
                {
                    foreach (var item in group)
                    {
                        item.HygieneIsPrivate = null;
                    }
                }
            }
        }
    }
}
