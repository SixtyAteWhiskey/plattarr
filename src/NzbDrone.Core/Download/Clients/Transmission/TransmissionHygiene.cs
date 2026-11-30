using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Download.Clients.Transmission
{
    public abstract partial class TransmissionBase : IHygieneTransferClient, IHygieneFileClient, IHygieneCategoryClient
    {
        public bool SupportsHygieneTags => SupportsLabels;
        public bool CanSkipHygieneFiles => true;
        public bool CanUseHygieneAllowlist => true;

        public List<HygieneTransfer> GetHygieneTransfers()
        {
            return _proxy.GetTorrents(null, Settings).Select(torrent =>
            {
                TryGetCategory(torrent, new OsPath(torrent.DownloadDir), out var category);
                return new HygieneTransfer
                {
                    DownloadId = torrent.HashString.ToUpperInvariant(),
                    Title = torrent.Name,
                    Category = category ?? torrent.Labels.FirstOrDefault() ?? new OsPath(torrent.DownloadDir).FileName,
                    Tags = torrent.Labels.ToArray(),
                    Trackers = torrent.TrackerStats?.Select(tracker => tracker.Announce).ToArray() ?? Array.Empty<string>(),
                    IsPrivate = torrent.IsPrivate,
                    Completed = torrent.TotalSize > 0 && torrent.LeftUntilDone == 0 && torrent.Status is TransmissionTorrentStatus.Seeding or TransmissionTorrentStatus.SeedingWait or TransmissionTorrentStatus.Stopped,
                    Stopped = torrent.Status == TransmissionTorrentStatus.Stopped,
                    Errored = torrent.Error == 3,
                    Ratio = torrent.DownloadedEver > 0 ? (double)torrent.UploadedEver / torrent.DownloadedEver : 0,
                    SeedingSeconds = torrent.SecondsSeeding,
                    Seeders = torrent.TrackerStats?.Where(tracker => tracker.SeederCount >= 0).Select(tracker => tracker.SeederCount).DefaultIfEmpty(null).Max(),
                    TrackerUnregistered = torrent.TrackerStats?.Any(tracker => tracker.LastAnnounceResult?.Contains("unregistered", StringComparison.OrdinalIgnoreCase) == true ||
                        tracker.LastAnnounceResult?.Contains("not registered", StringComparison.OrdinalIgnoreCase) == true),
                    ContentPath = string.IsNullOrWhiteSpace(torrent.DownloadDir) ? null :
                        GetOutputPath(_remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(torrent.DownloadDir)), torrent).ToString()
                };
            }).ToList();
        }

        public void SetHygieneStopped(string downloadId, bool stopped) => _proxy.SetStopped(downloadId, stopped, Settings);

        public void MarkHygieneTransfer(string downloadId, string value, bool useTag)
        {
            if (!SupportsLabels)
            {
                throw new NotSupportedException("Hygiene category changes require Transmission 4 or later.");
            }

            var torrent = _proxy.GetTorrents(new[] { downloadId }, Settings).Single();
            var labels = torrent.Labels.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!useTag)
            {
                labels.ExceptWith(Settings.MonitoredCategories());
            }

            labels.Add(value);
            _proxy.SetTorrentLabels(downloadId, labels, Settings);
        }

        public string ChangeToPostImportCategory(string downloadId, MediaKind kind)
        {
            var category = Settings.For(kind).ImportedCategory;
            if (!SupportsLabels || string.IsNullOrWhiteSpace(category) || category == Settings.For(kind).Category)
            {
                return "unconfigured";
            }

            MarkHygieneTransfer(downloadId, category, false);
            return _proxy.GetTorrents(new[] { downloadId }, Settings).Any(torrent => torrent.Labels.Contains(category))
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

    public partial class TransmissionProxy
    {
        public void SetStopped(string hash, bool stopped, TransmissionSettings settings)
        {
            ProcessRequest(stopped ? "torrent-stop" : "torrent-start", new { ids = new[] { hash } }, settings);
        }

        public void SkipFiles(string hash, IReadOnlyCollection<int> indexes, TransmissionSettings settings)
        {
            ProcessRequest("torrent-set", new Dictionary<string, object> { ["ids"] = new[] { hash }, ["files-unwanted"] = indexes }, settings);
        }

        public List<HygieneTransferFile> GetHygieneFiles(string hash, TransmissionSettings settings)
        {
            var response = ProcessRequest("torrent-get", new { ids = new[] { hash }, fields = new[] { "files", "fileStats" } }, settings);
            var torrents = response.Arguments["torrents"] as JArray;
            if (torrents?.Count != 1 || torrents[0]["files"] is not JArray files ||
                torrents[0]["fileStats"] is not JArray stats || files.Count != stats.Count)
            {
                throw new DownloadClientException("The client returned incomplete file information.");
            }

            return files.Select((file, index) => new HygieneTransferFile
            {
                Index = index,
                Name = file.Value<string>("name"),
                Priority = (stats[index].Value<bool?>("wanted") ?? throw new DownloadClientException("A file priority is missing.")) ? 1 : 0
            }).ToList();
        }
    }
}
