using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Indexers;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Hygiene
{
    public static class HygieneRuleSafeguards
    {
        public static HygieneRule MatchForItem(IEnumerable<HygieneRule> rules, IHygieneRuleService ruleService, string reasonCode, int mediaKind, QueueItem item)
        {
            var privacy = item.Protocol == DownloadProtocol.Torrent ? HygieneDownloadIdentity.Privacy(item) : null;
            var scope = privacy switch
            {
                IndexerPrivacy.Public => "public",
                IndexerPrivacy.Private or IndexerPrivacy.SemiPrivate => "private",
                _ => null
            };

            // Match keeps its media/client specificity order. LINQ's stable sort
            // lets an exact privacy scope win when those scopes are equal.
            var applicable = rules.Where(rule => rule.TorrentPrivacyScope is null or "all" ||
                                                 (scope != null && rule.TorrentPrivacyScope == scope))
                .OrderByDescending(rule => scope != null && rule.TorrentPrivacyScope == scope)
                .ThenByDescending(rule => rule.Enabled)
                .ThenBy(rule => rule.Priority).ThenBy(rule => rule.Id).ToList();

            // Keep media/client and privacy overrides ahead of the ordered ranges.
            // An out-of-range scoped policy must not fall through to a broader policy.
            var scoped = ruleService.Match(applicable, reasonCode, mediaKind, item.DownloadClientId);
            if (scoped == null)
            {
                return null;
            }

            var sameScope = applicable.Where(rule => rule.ReasonCode == reasonCode &&
                rule.MediaKind == scoped.MediaKind && rule.DownloadClientId == scoped.DownloadClientId &&
                rule.TorrentPrivacyScope == scoped.TorrentPrivacyScope).ToList();
            var matching = sameScope.Where(rule => ApplicabilityMatches(item, rule) && RangeHold(item, rule, reasonCode) == null).ToList();
            if (reasonCode == "download-slow")
            {
                return matching.FirstOrDefault(rule => rule.Enabled && IsSlow(item, rule)) ?? matching.FirstOrDefault() ?? scoped;
            }

            return matching.FirstOrDefault() ?? scoped;
        }

        public static bool IsSlow(QueueItem item, HygieneRule rule) =>
            (rule.MinimumDownloadRateKiBps > 0 && item.DownloadRateBytesPerSecond is >= 0 &&
             item.DownloadRateBytesPerSecond.Value < rule.MinimumDownloadRateKiBps * 1024L) ||
            (rule.MaximumDownloadHours > 0 && item.Added.HasValue &&
             DateTime.UtcNow - item.Added.Value >= TimeSpan.FromHours(rule.MaximumDownloadHours));

        public static bool ApplicabilityMatches(QueueItem item, HygieneRule rule)
        {
            if (rule.AppliesTo is null or "all")
            {
                return true;
            }

            return item.RemoteRelease?.IsUpgradeDownload is { } upgrade && upgrade == (rule.AppliesTo == "upgrade");
        }

        public static string HoldReason(QueueItem item, HygieneRule rule, string reasonCode)
        {
            if (item.HygieneInternetUnavailable)
            {
                return "The Internet connectivity check failed. Hygiene strikes and actions are paused.";
            }

            if (item.DownloadClientNetworkUnavailable)
            {
                return "Hygiene strikes and actions are paused until the download client's network connection can be verified.";
            }

            if (rule == null)
            {
                return null;
            }

            if (Ignored(item, rule.IgnoredDownloads))
            {
                return "This download matches an ignore value on the rule.";
            }

            if (!ApplicabilityMatches(item, rule))
            {
                return "The library files do not match this rule's new-download or upgrade scope. Mixed, Music, and unmatched downloads need an All rule.";
            }

            if (item.Protocol == DownloadProtocol.Torrent && rule.TorrentPrivacyScope != "all")
            {
                var privacy = HygieneDownloadIdentity.Privacy(item);
                if (privacy == null)
                {
                    return "Torrent privacy is unverified for this rule's privacy scope.";
                }

                var isPrivate = privacy is IndexerPrivacy.Private or IndexerPrivacy.SemiPrivate;
                if ((rule.TorrentPrivacyScope == "private") != isPrivate)
                {
                    return "Torrent privacy is outside this rule's scope.";
                }
            }

            if (reasonCode == "import-blocked" && !FailedImportMatches(item.StatusMessages, rule))
            {
                return "The failed-import messages do not pass this rule's reason filter.";
            }

            if (rule.IgnoreWhileAlternateSpeedActive && item.DownloadClientAlternateSpeedActive &&
                (reasonCode == "download-slow" || (reasonCode == "download-unstable" && !item.DownloadClientStalled)))
            {
                return "The download client is using alternate speed limits or their state could not be checked.";
            }

            return RangeHold(item, rule, reasonCode);
        }

        private static string RangeHold(QueueItem item, HygieneRule rule, string reasonCode)
        {
            if (reasonCode is ("download-stalled" or "download-slow" or "download-unstable") &&
                (rule.MinimumCompletionPercent > 0 || rule.MaximumCompletionPercent < 100 ||
                 rule.MinimumTorrentSizeBytes > 0 || rule.MaximumTorrentSizeBytes > 0))
            {
                if (item.Size <= 0 || item.SizeLeft < 0 || item.SizeLeft > item.Size)
                {
                    return "Torrent size or completion is unavailable for the rule safeguards.";
                }

                var completion = 100 * (1 - (item.SizeLeft / item.Size));
                if ((rule.MinimumCompletionPercent > 0 && completion <= rule.MinimumCompletionPercent) || completion > rule.MaximumCompletionPercent)
                {
                    return "Torrent completion is outside this rule's permitted range.";
                }

                if (item.Size < rule.MinimumTorrentSizeBytes)
                {
                    return "Torrent size is below this rule's minimum.";
                }

                if (rule.MaximumTorrentSizeBytes > 0 && item.Size > rule.MaximumTorrentSizeBytes)
                {
                    return "Torrent size exceeds this rule's maximum.";
                }
            }

            return null;
        }

        public static bool Ignored(QueueItem item, string values)
        {
            foreach (var value in Lines(values))
            {
                if (Same(value, item.DownloadId) || Same(value, item.DownloadCategory) || Same(value, item.DownloadClient) ||
                    (item.DownloadTags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(tag => Same(value, tag)) ||
                    TrackerMatches(value, item.DownloadTracker))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool FailedImportMatches(IEnumerable<TrackedDownloadStatusMessage> messages, HygieneRule rule)
        {
            var mode = rule.FailedImportPatternMode ?? "all";
            if (mode == "all")
            {
                return true;
            }

            var patterns = Lines(rule.FailedImportPatterns).ToList();
            var matched = (messages ?? Enumerable.Empty<TrackedDownloadStatusMessage>())
                .SelectMany(x => x.Messages ?? new List<string>())
                .Any(message => patterns.Any(pattern => message?.Contains(pattern, StringComparison.OrdinalIgnoreCase) == true));
            return mode == "include" ? matched : !matched;
        }

        private static bool TrackerMatches(string value, string tracker)
        {
            if (!Uri.TryCreate(tracker, UriKind.Absolute, out var uri))
            {
                return false;
            }

            return Same(value, uri.Host) || uri.Host.EndsWith("." + value, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(left, right?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> Lines(string value)
        {
            return (value ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0);
        }
    }
}
