using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Download.Clients.UTorrent
{
    public class UTorrentProperties
    {
        public string Hash { get; set; }
        public int? Pex { get; set; }
        public string Trackers { get; set; }
    }

    public partial class UTorrent : IHygieneTransferClient, IHygieneFileClient, IHygieneCategoryClient
    {
        public bool SupportsHygieneTags => false;
        public bool CanSkipHygieneFiles => true;
        public bool CanUseHygieneAllowlist => true;

        public List<HygieneTransfer> GetHygieneTransfers()
        {
            var torrents = _proxy.GetTorrents(null, Settings).Torrents
                ?? throw new DownloadClientException("A complete torrent inventory is required.");
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return torrents.Select(torrent =>
            {
                var properties = _proxy.GetProperties(torrent.Hash, Settings);
                var path = string.IsNullOrWhiteSpace(torrent.RootDownloadPath) ? default :
                    _remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(torrent.RootDownloadPath));
                var completed = long.TryParse(Convert.ToString(torrent.DateCompleted, CultureInfo.InvariantCulture), out var timestamp) && timestamp > 0 && timestamp <= now;
                return new HygieneTransfer
                {
                    DownloadId = torrent.Hash.ToUpperInvariant(),
                    Title = torrent.Name,
                    Category = torrent.Label,
                    Trackers = (properties.Trackers ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    IsPrivate = properties.Pex.HasValue ? properties.Pex == -1 : null,
                    Completed = torrent.Remaining == 0 && torrent.Progress == 1.0 && torrent.Status.HasFlag(UTorrentTorrentStatus.Checked),
                    Stopped = !torrent.Status.HasFlag(UTorrentTorrentStatus.Started),
                    Errored = torrent.Status.HasFlag(UTorrentTorrentStatus.Error),
                    Ratio = torrent.Ratio,
                    SeedingSeconds = completed ? now - timestamp : null,
                    Seeders = torrent.SeedsInSwarm >= 0 ? torrent.SeedsInSwarm : null,
                    ContentPath = string.IsNullOrWhiteSpace(torrent.RootDownloadPath) ? null : (path.FileName == torrent.Name ? path : path + torrent.Name).ToString()
                };
            }).ToList();
        }

        public void SetHygieneStopped(string downloadId, bool stopped) => _proxy.SetState(downloadId, stopped ? UTorrentState.Stop : UTorrentState.Start, Settings);

        public void MarkHygieneTransfer(string downloadId, string value, bool useTag)
        {
            if (useTag)
            {
                throw new NotSupportedException("uTorrent supports labels, not tags.");
            }

            _proxy.SetTorrentLabel(downloadId, value, Settings);
        }

        public string ChangeToPostImportCategory(string downloadId, MediaKind kind)
        {
            var category = Settings.For(kind).ImportedCategory;
            if (string.IsNullOrWhiteSpace(category) || category == Settings.For(kind).Category)
            {
                return "unconfigured";
            }

            MarkHygieneTransfer(downloadId, category, false);
            return _proxy.GetTorrents(null, Settings).Torrents.Any(torrent => string.Equals(torrent.Hash, downloadId, StringComparison.OrdinalIgnoreCase) && torrent.Label == category)
                ? "observed-category" : "unverified";
        }

        public List<string> GetHygieneFileNames(string downloadId) => _proxy.GetHygieneFiles(downloadId, Settings).Select(file => file.Name).ToList();

        public string SkipHygieneFiles(string downloadId, IReadOnlyCollection<string> blockedFiles, IReadOnlyCollection<string> allowedFiles)
        {
            var selected = HygieneFileSelection.Select(_proxy.GetHygieneFiles(downloadId, Settings), blockedFiles, allowedFiles);
            if (selected == null)
            {
                return "files-changed";
            }

            _proxy.SkipFiles(downloadId, selected, Settings);
            return HygieneFileSelection.Verify(_proxy.GetHygieneFiles(downloadId, Settings), blockedFiles, allowedFiles)
                ? "observed-skipped" : "unverified";
        }
    }

    public partial class UTorrentProxy
    {
        public UTorrentProperties GetProperties(string hash, UTorrentSettings settings)
        {
            var response = ProcessRequest(BuildRequest(settings).AddQueryParam("action", "getprops").AddQueryParam("hash", hash), settings);
            var properties = response.Props?.SingleOrDefault();
            if (properties == null || !string.Equals(properties.Hash, hash, StringComparison.OrdinalIgnoreCase))
            {
                throw new DownloadClientException("The client returned incomplete torrent properties.");
            }

            return properties;
        }

        public void SkipFiles(string hash, IReadOnlyCollection<int> indexes, UTorrentSettings settings)
        {
            var request = BuildRequest(settings).AddQueryParam("action", "setprio").AddQueryParam("hash", hash).AddQueryParam("p", 0);
            foreach (var index in indexes)
            {
                request.AddQueryParam("f", index);
            }

            ProcessRequest(request, settings);
        }

        public List<HygieneTransferFile> GetHygieneFiles(string hash, UTorrentSettings settings)
        {
            var response = ProcessRequest(BuildRequest(settings).AddQueryParam("action", "getfiles").AddQueryParam("hash", hash), settings);
            if (response.Files?.Count != 2 || !string.Equals(response.Files[0].Value<string>(), hash, StringComparison.OrdinalIgnoreCase) || response.Files[1] is not JArray files)
            {
                throw new DownloadClientException("The client returned incomplete file information.");
            }

            return files.Select((file, index) =>
            {
                if (file is not JArray values || values.Count < 4 || values[3].Type != JTokenType.Integer)
                {
                    throw new DownloadClientException("A file name or priority is missing.");
                }

                return new HygieneTransferFile { Index = index, Name = values[0].Value<string>(), Priority = values[3].Value<int>() };
            }).ToList();
        }
    }
}
