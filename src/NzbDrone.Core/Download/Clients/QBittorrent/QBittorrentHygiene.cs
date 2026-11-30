using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Disk;

namespace NzbDrone.Core.Download.Clients.QBittorrent
{
    public partial class QBittorrent : IHygieneTransferClient
    {
        public bool SupportsHygieneTags => ProxyApiVersion >= new Version(2, 3);

        public List<HygieneTransfer> GetHygieneTransfers()
        {
            if (GetConnectionStatus() == "disconnected")
            {
                throw new DownloadClientUnavailableException("The torrent network is unavailable.");
            }

            return Proxy.GetTorrents(null, Settings).Select(torrent =>
            {
                var properties = Proxy.GetTorrentProperties(torrent.Hash, Settings);
                var trackers = Proxy.GetTrackers(torrent.Hash, Settings);
                return new HygieneTransfer
                {
                    DownloadId = torrent.Hash.ToUpperInvariant(),
                    Title = torrent.Name,
                    Category = torrent.Category ?? torrent.Label,
                    Tags = (torrent.Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    Trackers = trackers.Select(tracker => tracker.Url).Where(url => Uri.TryCreate(url, UriKind.Absolute, out _)).ToArray(),
                    IsPrivate = torrent.IsPrivate ?? properties.Private ?? properties.IsPrivate,
                    Completed = torrent.Progress >= 1 && torrent.State is "pausedUP" or "stoppedUP" or "uploading" or "stalledUP" or "queuedUP" or "forcedUP",
                    Stopped = torrent.State is "pausedUP" or "stoppedUP" or "pausedDL" or "stoppedDL",
                    Errored = torrent.State is "error" or "missingFiles",
                    Ratio = torrent.Ratio,
                    SeedingSeconds = torrent.SeedingTime ?? properties.SeedingTime,
                    Seeders = torrent.Seeders >= 0 ? torrent.Seeders : null,
                    LastActivity = torrent.LastActivity > 0 ? DateTimeOffset.FromUnixTimeSeconds(torrent.LastActivity).UtcDateTime : null,
                    TrackerUnregistered = trackers.Any(tracker => tracker.Status == 4 &&
                        (tracker.Msg?.Contains("unregistered", StringComparison.OrdinalIgnoreCase) == true ||
                         tracker.Msg?.Contains("not registered", StringComparison.OrdinalIgnoreCase) == true)),
                    ContentPath = string.IsNullOrWhiteSpace(torrent.ContentPath) ? null :
                        _remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(torrent.ContentPath)).ToString()
                };
            }).ToList();
        }

        public void SetHygieneStopped(string downloadId, bool stopped)
        {
            Proxy.SetStopped(downloadId.ToLowerInvariant(), stopped, Settings);
        }

        public void MarkHygieneTransfer(string downloadId, string value, bool useTag)
        {
            if (useTag)
            {
                Proxy.AddTags(downloadId.ToLowerInvariant(), value, Settings);
            }
            else
            {
                Proxy.SetTorrentLabel(downloadId.ToLowerInvariant(), value, Settings);
            }
        }
    }

    public partial class QBittorrentProxyV2
    {
        public void SetStopped(string hash, bool stopped, QBittorrentSettings settings)
        {
            var modern = GetApiVersion(settings) >= new Version(2, 11);
            var action = stopped ? (modern ? "stop" : "pause") : (modern ? "start" : "resume");
            ProcessRequest(BuildRequest(settings).Resource("/api/v2/torrents/" + action).Post().AddFormParameter("hashes", hash), settings, false);
        }

        public void AddTags(string hash, string tags, QBittorrentSettings settings)
        {
            var request = BuildRequest(settings).Resource("/api/v2/torrents/addTags").Post().AddFormParameter("hashes", hash).AddFormParameter("tags", tags);
            ProcessRequest(request, settings, false);
        }

        public List<QBittorrentTracker> GetTrackers(string hash, QBittorrentSettings settings)
        {
            var request = BuildRequest(settings).Resource("/api/v2/torrents/trackers").AddQueryParam("hash", hash);
            return ProcessRequest<List<QBittorrentTracker>>(request, settings, false);
        }
    }
}
