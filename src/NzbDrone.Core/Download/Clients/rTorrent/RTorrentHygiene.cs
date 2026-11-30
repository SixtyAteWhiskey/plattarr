using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Download.Clients.RTorrent
{
    public partial class RTorrent : IHygieneTransferClient, IHygieneFileClient, IHygieneCategoryClient
    {
        public bool SupportsHygieneTags => false;
        public bool CanSkipHygieneFiles => true;
        public bool CanUseHygieneAllowlist => true;

        public List<HygieneTransfer> GetHygieneTransfers()
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return _proxy.GetTorrents(Settings).Select(torrent => new HygieneTransfer
            {
                DownloadId = torrent.Hash.ToUpperInvariant(),
                Title = torrent.Name,
                Category = torrent.Category,
                Trackers = _proxy.GetTrackers(torrent.Hash, Settings).ToArray(),
                IsPrivate = torrent.IsPrivate,
                Completed = torrent.IsFinished,
                Stopped = !torrent.IsActive,
                Ratio = torrent.Ratio / 1000.0,
                SeedingSeconds = torrent.FinishedTime > 0 && torrent.FinishedTime <= now ? now - torrent.FinishedTime : null,
                ContentPath = string.IsNullOrWhiteSpace(torrent.Path) ? null :
                    _remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(torrent.Path)).ToString()
            }).ToList();
        }

        public void SetHygieneStopped(string downloadId, bool stopped) => _proxy.SetStopped(downloadId, stopped, Settings);

        public void MarkHygieneTransfer(string downloadId, string value, bool useTag)
        {
            if (useTag)
            {
                throw new NotSupportedException("rTorrent supports labels, not tags.");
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
            return _proxy.GetTorrents(Settings).Any(torrent => string.Equals(torrent.Hash, downloadId, StringComparison.OrdinalIgnoreCase) && torrent.Category == category)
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

    public partial class RTorrentProxy
    {
        public void SetStopped(string hash, bool stopped, RTorrentSettings settings)
        {
            ExecuteRequest(settings, stopped ? "d.stop" : "d.start", hash);
        }

        public void SkipFiles(string hash, IReadOnlyCollection<int> indexes, RTorrentSettings settings)
        {
            foreach (var index in indexes)
            {
                ExecuteRequest(settings, "f.priority.set", $"{hash}:f{index}", 0);
            }

            ExecuteRequest(settings, "d.update_priorities", hash);
        }

        private static List<XElement[]> ReadHygieneRows(XDocument document)
        {
            var data = document.XPathSelectElement("./methodResponse/params/param/value/array/data")
                ?? throw new DownloadClientException("The client returned incomplete array information.");
            return data.Elements("value").Select(row => row.Element("array")?.Element("data")?.Elements("value").ToArray()
                ?? throw new DownloadClientException("The client returned an invalid array row.")).ToList();
        }

        public List<string> GetTrackers(string hash, RTorrentSettings settings)
        {
            return ReadHygieneRows(ExecuteRequest(settings, "t.multicall", hash, "", "t.url="))
                .Select(row => row.Length == 1 ? row[0].Value : throw new DownloadClientException("A tracker URL is missing.")).ToList();
        }

        public List<HygieneTransferFile> GetHygieneFiles(string hash, RTorrentSettings settings)
        {
            return ReadHygieneRows(ExecuteRequest(settings, "f.multicall", hash, "", "f.path=", "f.priority="))
                .Select((row, index) =>
                {
                    if (row.Length != 2 || !int.TryParse(row[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority))
                    {
                        throw new DownloadClientException("A file name or priority is missing.");
                    }

                    return new HygieneTransferFile { Index = index, Name = row[0].Value, Priority = priority };
                }).ToList();
        }
    }
}
