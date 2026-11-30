using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Serializer;

namespace NzbDrone.Core.Download.Clients.Sabnzbd
{
    public partial class Sabnzbd : IHygieneInventoryClient
    {
        public List<HygieneTransfer> GetHygieneTransfers()
        {
            var status = _proxy.GetFullStatus(Settings);
            if (string.IsNullOrWhiteSpace(status?.DownloadDir) || string.IsNullOrWhiteSpace(status.CompleteDir))
            {
                throw new DownloadClientException("SABnzbd did not supply its download directories.");
            }

            var history = new List<SabnzbdHistoryItem>();
            int? total = null;
            for (var start = 0; start < 100000; start += 1000)
            {
                var page = _proxy.GetHygieneHistory(start, 1000, Settings);
                if (page?.Items == null || page.Total == null || page.Total < 0 ||
                    (total != null && total != page.Total) || page.Items.Count > 1000)
                {
                    throw new DownloadClientException("SABnzbd history changed or could not be read completely.");
                }

                total = page.Total;
                history.AddRange(page.Items);
                if (history.Count >= total)
                {
                    break;
                }

                if (page.Items.Count == 0)
                {
                    throw new DownloadClientException("SABnzbd returned an incomplete history page.");
                }
            }

            if (history.Count != total || history.Any(item => string.IsNullOrEmpty(item.Id)) ||
                history.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != history.Count)
            {
                throw new DownloadClientException("SABnzbd history is incomplete or contains duplicate jobs.");
            }

            var result = history.Where(item => item.Status != SabnzbdDownloadStatus.Deleted).Select(item => new HygieneTransfer
            {
                DownloadId = item.Id,
                Title = item.Title,
                Category = item.Category,
                Completed = item.Status == SabnzbdDownloadStatus.Completed,
                ContentPath = MapPath(item.Storage)
            }).ToList();

            // The API does not expose a reliable path for every active queue entry. Never scan
            // inside its temporary root, and protect the completed root during post-processing.
            result.Add(new HygieneTransfer { DownloadId = "reserved:temporary", Title = "Temporary download directory", ContentPath = MapPath(status.DownloadDir) });
            result.Add(new HygieneTransfer
            {
                DownloadId = "reserved:completed",
                Title = "Completed download directory",
                ContentPath = MapPath(status.CompleteDir),
                ProtectRootOnly = history.All(item => item.Status is SabnzbdDownloadStatus.Completed or SabnzbdDownloadStatus.Failed or SabnzbdDownloadStatus.Deleted)
            });
            return result;
        }

        private string MapPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new DownloadClientException("SABnzbd did not supply a job path.");
            }

            return _remotePathMappingService.RemapRemoteToLocal(Settings.Host, new OsPath(path)).FullPath;
        }
    }

    public partial class SabnzbdProxy
    {
        public SabnzbdHistory GetHygieneHistory(int start, int limit, SabnzbdSettings settings)
        {
            var request = BuildRequest("history", settings);
            request.AddQueryParam("start", start);
            request.AddQueryParam("limit", limit);
            var response = JObject.Parse(ProcessRequest(request, settings));
            return Json.Deserialize<SabnzbdHistory>(response["history"]?.ToString() ?? "null");
        }
    }
}
