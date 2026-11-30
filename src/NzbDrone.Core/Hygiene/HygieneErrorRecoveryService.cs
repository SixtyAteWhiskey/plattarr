using System;
using System.Linq;
using NLog;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Indexers;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneErrorRecoveryService
    {
        void OnStrike(QueueItem item, HygieneRule rule, HygieneQueueState state);
    }

    public class HygieneErrorRecoveryService : IHygieneErrorRecoveryService
    {
        private readonly IHygieneEventService _activity;
        private readonly IConfigService _config;
        private readonly IProvideDownloadClient _clients;
        private readonly IHygieneConnectivityService _connectivity;
        private readonly Logger _logger;

        public HygieneErrorRecoveryService(IConfigService config, IProvideDownloadClient clients, IHygieneConnectivityService connectivity, IHygieneEventService activity, Logger logger)
        {
            _config = config;
            _clients = clients;
            _connectivity = connectivity;
            _logger = logger;
            _activity = activity;
        }

        public void OnStrike(QueueItem item, HygieneRule rule, HygieneQueueState state)
        {
            if (!_config.HygieneActionsEnabled || !_config.HygieneResumeErroredEnabled || !item.DownloadClientErrored ||
                rule?.Enabled != true || state.Strikes <= 0 || state.Strikes >= rule.StrikeLimit ||
                item.Protocol != DownloadProtocol.Torrent || item.RemoteRelease?.Release?.IndexerPrivacy == null ||
                (item.RemoteRelease.Release.IndexerPrivacy != IndexerPrivacy.Public && rule.PrivateTorrentAction == "hold") ||
                HygieneRuleSafeguards.HoldReason(item, rule, state.ReasonCode) != null || _connectivity.IsUnavailable(true))
            {
                return;
            }

            try
            {
                var client = _clients.Get(item.DownloadClientId);
                var fresh = client.GetItems().SingleOrDefault(download => string.Equals(download.DownloadId, item.DownloadId, StringComparison.OrdinalIgnoreCase));
                if (fresh?.DownloadClientErrored != true || fresh.DownloadClientNetworkUnavailable || client is not IHygieneTransferClient recovery)
                {
                    return;
                }

                recovery.SetHygieneStopped(item.DownloadId, false);
                Record(item, rule, state, "ResumeRequested");
                _logger.Info("Hygiene requested an errored torrent resume for client {0}, rule {1}, strike {2}. Recovery is confirmed on a later queue refresh.", item.DownloadClientId, rule.Id, state.Strikes);
            }
            catch (Exception)
            {
                Record(item, rule, state, "ResumeFailed");

                // The strike was persisted before this attempt, so refreshes cannot replay it.
                _logger.Warn("Hygiene could not resume an errored torrent for client {0}, rule {1}. The next strike can try again.", item.DownloadClientId, rule.Id);
            }
        }

        private void Record(QueueItem item, HygieneRule rule, HygieneQueueState state, string eventType)
        {
            _activity.Record(new HygieneEventEntry
            {
                DeduplicationKey = $"resume:{item.DownloadClientId}:{item.DownloadId}:{state.LastStrikeAt:O}",
                EventType = eventType, MediaKind = state.MediaKind, ReferenceId = rule.Id, Reason = "client-failed"
            });
        }
    }
}
