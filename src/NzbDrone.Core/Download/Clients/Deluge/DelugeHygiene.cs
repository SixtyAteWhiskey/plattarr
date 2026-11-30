using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Download.Clients.Deluge
{
    public partial class Deluge : IHygieneTransferClient, IHygieneFileClient, IHygieneCategoryClient
    {
        public bool SupportsHygieneTags => false;
        public bool CanSkipHygieneFiles => true;
        public bool CanUseHygieneAllowlist => true;

        public List<HygieneTransfer> GetHygieneTransfers()
        {
            return _proxy.GetTorrents(Settings).Select(torrent => new HygieneTransfer
            {
                DownloadId = torrent.Hash.ToUpperInvariant(),
                Title = torrent.Name,
                Category = torrent.Label,
                Trackers = torrent.Trackers?.Select(tracker => tracker.Url).ToArray() ?? Array.Empty<string>(),
                IsPrivate = torrent.IsPrivate,
                Completed = torrent.IsFinished && torrent.State != DelugeTorrentStatus.Checking,
                Stopped = torrent.State == DelugeTorrentStatus.Paused,
                Errored = torrent.State == DelugeTorrentStatus.Error,
                Ratio = torrent.Ratio,
                SeedingSeconds = torrent.SeedingTime,
                Seeders = torrent.TotalSeeds >= 0 ? torrent.TotalSeeds : null,
                ContentPath = string.IsNullOrWhiteSpace(torrent.DownloadPath) ? null :
                    (_remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(torrent.DownloadPath)) + torrent.Name).ToString()
            }).ToList();
        }

        public void SetHygieneStopped(string downloadId, bool stopped) => _proxy.SetStopped(downloadId.ToLowerInvariant(), stopped, Settings);

        public void MarkHygieneTransfer(string downloadId, string value, bool useTag)
        {
            if (useTag)
            {
                throw new NotSupportedException("Deluge supports labels, not tags.");
            }

            _proxy.SetTorrentLabel(downloadId.ToLowerInvariant(), value, Settings);
        }

        public string ChangeToPostImportCategory(string downloadId, MediaKind kind)
        {
            var category = Settings.For(kind).ImportedCategory;
            if (string.IsNullOrWhiteSpace(category) || category == Settings.For(kind).Category)
            {
                return "unconfigured";
            }

            MarkHygieneTransfer(downloadId, category, false);
            return _proxy.GetTorrentsByLabel(category, Settings).Any(torrent => string.Equals(torrent.Hash, downloadId, StringComparison.OrdinalIgnoreCase))
                ? "observed-category" : "unverified";
        }

        public List<string> GetHygieneFileNames(string downloadId) => _proxy.GetHygieneFiles(downloadId.ToLowerInvariant(), Settings).Select(file => file.Name).ToList();

        public string SkipHygieneFiles(string downloadId, IReadOnlyCollection<string> blockedFiles, IReadOnlyCollection<string> allowedFiles)
        {
            var files = _proxy.GetHygieneFiles(downloadId.ToLowerInvariant(), Settings);
            var selected = HygieneFileSelection.Select(files, blockedFiles, allowedFiles);
            if (selected == null || !files.Select(file => file.Index).OrderBy(index => index).SequenceEqual(Enumerable.Range(0, files.Count)))
            {
                return "files-changed";
            }

            var priorities = files.OrderBy(file => file.Index).Select(file => selected.Contains(file.Index) ? 0 : file.Priority).ToArray();
            _proxy.SetTorrentConfiguration(downloadId.ToLowerInvariant(), "file_priorities", priorities, Settings);
            return HygieneFileSelection.Verify(_proxy.GetHygieneFiles(downloadId.ToLowerInvariant(), Settings), blockedFiles, allowedFiles)
                ? "observed-skipped" : "unverified";
        }
    }

    public partial class DelugeProxy
    {
        public List<HygieneTransferFile> GetHygieneFiles(string hash, DelugeSettings settings)
        {
            var result = ProcessRequest<JObject>(settings, "core.get_torrent_status", hash, new[] { "files", "file_priorities" });
            var files = result["files"] as JArray;
            var priorities = result["file_priorities"] as JArray;
            if (files == null || priorities == null || files.Count != priorities.Count)
            {
                throw new DownloadClientException("The client returned incomplete file information.");
            }

            return files.Select(file =>
            {
                var index = file.Value<int?>("index") ?? throw new DownloadClientException("A file index is missing.");
                if (index < 0 || index >= priorities.Count || priorities[index].Type != JTokenType.Integer)
                {
                    throw new DownloadClientException("A file priority is missing.");
                }

                return new HygieneTransferFile { Index = index, Name = file.Value<string>("path"), Priority = priorities[index].Value<int>() };
            }).ToList();
        }

        public void SetStopped(string hash, bool stopped, DelugeSettings settings)
        {
            var method = stopped ? "core.pause_torrent" : "core.resume_torrent";
            if (GetMethods(settings).Contains(method + "s"))
            {
                method += "s";
            }

            ProcessRequest<object>(settings, method, (object)new[] { hash });
        }
    }
}
