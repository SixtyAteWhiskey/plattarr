using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Indexers;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneContentDecisionService
    {
        List<HygieneContentAssessment> Evaluate(IEnumerable<QueueItem> queue);
    }

    public class HygieneContentDecisionService : IHygieneContentDecisionService
    {
        private readonly IConfigService _config;
        private readonly IProvideDownloadClient _clients;
        private readonly IHygieneListSource _sources;
        private readonly IHygieneActionRepository _actions;
        private readonly IDownloadHistoryService _history;

        public HygieneContentDecisionService(
            IConfigService config,
            IProvideDownloadClient clients,
            IHygieneListSource sources,
            IHygieneActionRepository actions,
            IDownloadHistoryService history)
        {
            _config = config;
            _clients = clients;
            _sources = sources;
            _actions = actions;
            _history = history;
        }

        public List<HygieneContentAssessment> Evaluate(IEnumerable<QueueItem> queue)
        {
            var items = queue.Where(x => x.DownloadClientId > 0 && !string.IsNullOrWhiteSpace(x.DownloadId)).ToList();
            if (!_config.HygieneContentInspectionEnabled)
            {
                return new List<HygieneContentAssessment>();
            }

            List<HygieneContentMediaPolicy> policies;
            try
            {
                policies = HygieneContentMediaPolicy.Read(_config);
            }
            catch (Exception)
            {
                return items.Select(item => new HygieneContentAssessment
                {
                    QueueId = item.Id, Title = item.Title, Status = "patterns-unavailable",
                    Explanation = "The saved media content policies are invalid. Review Content settings."
                }).ToList();
            }

            var loaded = new Dictionary<int, (string Patterns, string ListType, bool Enabled, bool Failed)>();
            var results = new List<HygieneContentAssessment>();
            foreach (var item in items)
            {
                HygieneContentAssessment assessment;
                var mediaKind = (int?)(item.RemoteRelease?.Kind ?? item.Kind) ?? 0;
                if (!loaded.TryGetValue(mediaKind, out var policy))
                {
                    var custom = policies.SingleOrDefault(value => value.MediaKind == mediaKind);
                    policy = (null, custom?.ListType ?? _config.HygieneContentListType, custom?.Enabled ?? true, false);
                    if (policy.Enabled)
                    {
                        try
                        {
                            policy.Patterns = _sources.Load(custom?.Patterns ?? _config.HygieneContentPatterns,
                                custom?.PatternSource ?? _config.HygieneContentPatternSource);
                            HygieneContentPolicy.Validate(policy.Patterns, policy.ListType, true);
                        }
                        catch (Exception)
                        {
                            policy.Failed = true;
                        }
                    }

                    loaded[mediaKind] = policy;
                }

                try
                {
                    if (!policy.Enabled)
                    {
                        assessment = new HygieneContentAssessment { Status = "inspection-disabled", Explanation = "Content inspection is disabled for this media kind." };
                    }
                    else if (policy.Failed)
                    {
                        assessment = new HygieneContentAssessment { Status = "patterns-unavailable", Explanation = "The content pattern list could not be loaded or is invalid." };
                    }
                    else if (_clients.Get(item.DownloadClientId) is not IHygieneFileClient client)
                    {
                        assessment = new HygieneContentAssessment
                        {
                            Status = "unsupported-client",
                            Explanation = "This download client does not expose a supported file list."
                        };
                    }
                    else
                    {
                        assessment = HygieneContentPolicy.Inspect(
                            client.GetHygieneFileNames(item.DownloadId),
                            policy.Patterns,
                            policy.ListType,
                            _config.HygieneContentDeleteIfAnyFileBlocked);
                        if (policy.ListType == "allowlist" && !client.CanUseHygieneAllowlist)
                        {
                            assessment.Status = "unsupported-allowlist";
                            assessment.Explanation = "This client lists NZB file entries, which cannot verify unpacked content against an allowlist.";
                            assessment.WouldRemoveDownload = false;
                        }
                        else if (assessment.Status == "skip-blocked-files" && !client.CanSkipHygieneFiles)
                        {
                            assessment.Status = "unsupported-file-skip";
                            assessment.Explanation = "The client can list files but cannot mark individual files as skipped.";
                        }
                    }
                }
                catch (Exception)
                {
                    assessment = new HygieneContentAssessment
                    {
                        Status = "inspection-unavailable",
                        Explanation = "The download client file list could not be read."
                    };
                }

                assessment.QueueId = item.Id;
                assessment.Title = item.Title;
                assessment.ActionExplanation = ActionHold(item, assessment);
                results.Add(assessment);
            }

            return results;
        }

        private string ActionHold(QueueItem item, HygieneContentAssessment assessment)
        {
            if (item.HygieneInternetUnavailable)
            {
                return "Content actions are paused until the Internet connectivity check succeeds.";
            }

            if (item.DownloadClientNetworkUnavailable)
            {
                return "Content actions are paused until the download client's network connection can be verified.";
            }

            if (assessment.Status is not ("remove-download" or "skip-blocked-files"))
            {
                return assessment.Status == "unsupported-allowlist" ? assessment.Explanation :
                    "No content action is available for this item.";
            }

            if (!_config.HygieneActionsEnabled || !_config.HygieneContentActionsEnabled)
            {
                return "Automatic content actions are disabled.";
            }

            if ((!HygieneDownloadIdentity.HasContent(item.RemoteRelease) && !_config.HygieneProcessUnmappedContentEnabled) || item.TrackedDownloadState == NzbDrone.Core.Download.TrackedDownloads.TrackedDownloadState.Ignored)
            {
                return "The download is not a tracked media item.";
            }

            if (HygieneRuleSafeguards.Ignored(item, _config.HygieneContentIgnoredDownloads))
            {
                return "This download matches a content ignore value.";
            }

            if (item.Protocol == DownloadProtocol.Torrent)
            {
                var privacy = HygieneDownloadIdentity.Privacy(item);
                if (privacy == null || (privacy != IndexerPrivacy.Public &&
                    _config.HygieneContentPrivateAction is not ("skip-files" or "remove")))
                {
                    return "Private or unverified torrent releases require manual review.";
                }

                if (privacy != IndexerPrivacy.Public && assessment.WouldRemoveDownload && _config.HygieneContentPrivateAction != "remove")
                {
                    return "Private-torrent settings allow file skipping only. Whole-download removal is held.";
                }
            }

            var completed = _actions.FindLatest(item.DownloadClientId, item.DownloadId, "content-blocked");
            if (completed?.Status == "completed" &&
                !HygieneActionOccurrence.WasGrabbedAgain(completed, _history.GetLatestGrab(item.DownloadId)))
            {
                return "A content action already completed for this download ID.";
            }

            assessment.WouldAct = true;
            if (!HygieneDownloadIdentity.HasContent(item.RemoteRelease) && assessment.WouldRemoveDownload)
            {
                return "Remove only this client job. No media identity is available for blocklisting or replacement search.";
            }

            return assessment.WouldRemoveDownload
                ? "The executor will remove the client job, blocklist the release, and apply the configured replacement search."
                : "The executor will mark only the blocked files as not to download.";
        }
    }
}
