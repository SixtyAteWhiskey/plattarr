using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Indexers;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneQueueDecisionService
    {
        List<HygieneQueueAssessment> Evaluate(IEnumerable<NzbDrone.Core.Queue.Queue> queue);
    }

    // The preview and future action executor consume these same decisions.
    public class HygieneQueueDecisionService : IHygieneQueueDecisionService
    {
        private readonly IHygieneQueueEvaluator _evaluator;
        private readonly IHygieneQueueStateRepository _states;
        private readonly IHygieneRuleService _rules;
        private readonly IConfigService _config;
        private readonly IHygieneActionRepository _actions;
        private readonly IDownloadHistoryService _history;

        public HygieneQueueDecisionService(
            IHygieneQueueEvaluator evaluator,
            IHygieneQueueStateRepository states,
            IHygieneRuleService rules,
            IConfigService config,
            IHygieneActionRepository actions,
            IDownloadHistoryService history)
        {
            _evaluator = evaluator;
            _states = states;
            _rules = rules;
            _config = config;
            _actions = actions;
            _history = history;
        }

        public List<HygieneQueueAssessment> Evaluate(IEnumerable<NzbDrone.Core.Queue.Queue> queue)
        {
            var items = queue.ToList();
            var assessments = _evaluator.Evaluate(items);
            var states = _states.FindByIdentities(items.Select(x => (x.DownloadClientId, x.DownloadId)))
                .ToDictionary(x => (x.DownloadClientId, x.DownloadId));
            var rules = _rules.All();

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var assessment = assessments[i];
                HygieneQueueSignalClassifier.Apply(item, assessment, rules, _rules);
                var rule = HygieneRuleSafeguards.MatchForItem(rules, _rules, assessment.ReasonCode, (int?)assessment.Kind ?? 0, item);
                var signalHoldReason = HygieneRuleSafeguards.HoldReason(item, rule, assessment.ReasonCode);
                states.TryGetValue((item.DownloadClientId, item.DownloadId), out var state);
                var isSlowOrStalled = assessment.ReasonCode is "download-stalled" or "download-slow";
                var unstableRule = item.DownloadClientId > 0 && !string.IsNullOrWhiteSpace(item.DownloadId) &&
                                   (isSlowOrStalled || state?.UnstableStrikes > 0)
                    ? HygieneRuleSafeguards.MatchForItem(rules, _rules, "download-unstable", (int?)assessment.Kind ?? 0, item)
                    : null;
                var unstableStrikes = unstableRule != null && state?.UnstableRuleId == unstableRule.Id
                    ? state.UnstableStrikes
                    : 0;
                var unstableHoldReason = HygieneRuleSafeguards.HoldReason(item, unstableRule, "download-unstable");

                if (unstableRule?.Enabled == true)
                {
                    assessment.UnstableStrikes = unstableStrikes;
                    assessment.UnstableStrikeLimit = unstableRule.StrikeLimit;
                    assessment.UnstableRuleId = unstableRule.Id;
                }

                // A specific stalled/slow rule wins when it reaches its own limit.
                // Otherwise the cumulative rule can authorize the same download.
                var consecutiveRuleMatches = state?.ConsecutiveRuleId == null || state.ConsecutiveRuleId == rule?.Id;
                if (isSlowOrStalled && unstableHoldReason == null && signalHoldReason == null &&
                    !(rule?.Enabled == true && consecutiveRuleMatches && state?.ReasonCode == assessment.ReasonCode && state.Strikes >= rule.StrikeLimit))
                {
                    if (unstableRule?.Enabled == true && unstableStrikes >= unstableRule.StrikeLimit)
                    {
                        assessment.ReasonCode = "download-unstable";
                        assessment.Explanation += $" Slow or stalled signals have accumulated {unstableStrikes} strikes for this download.";
                        assessment.RecommendedAction = "Review this repeatedly slow or stalled download and its replacement options.";
                        rule = unstableRule;
                    }
                }

                assessment.Strikes = assessment.ReasonCode == "download-unstable" ? unstableStrikes
                    : consecutiveRuleMatches && state?.ReasonCode == assessment.ReasonCode ? state.Strikes : 0;
                assessment.StrikeLimit = rule?.StrikeLimit;
                assessment.RuleId = rule?.Id;
                assessment.RuleEnabled = rule?.Enabled == true;
                assessment.DeleteFilesOnFailure = rule?.DeleteFilesOnFailure == true;
                assessment.SearchForReplacement = rule?.SearchForReplacement == true && HygieneDownloadIdentity.HasContent(item.RemoteRelease);
                assessment.ActionMode = ActionMode(item, rule);
                assessment.DeleteFilesOnFailure &= assessment.ActionMode == "remove";
                assessment.IgnoredDownloads = rule?.IgnoredDownloads;
                var holdReason = !string.IsNullOrWhiteSpace(item.HygieneImportRescueStatus)
                    ? $"Force-import rescue is {item.HygieneImportRescueStatus}; cleanup and strikes are held."
                    : signalHoldReason ?? HygieneRuleSafeguards.HoldReason(item, rule, assessment.ReasonCode);
                assessment.Eligible = holdReason == null && assessment.RuleEnabled && assessment.Strikes >= rule.StrikeLimit;
                assessment.RuleExplanation = rule == null ? "No monitoring rule is configured for this reason and scope."
                    : !rule.Enabled ? "The matching monitoring rule is disabled."
                    : holdReason != null ? holdReason
                    : assessment.Eligible ? "The strike threshold is reached."
                    : $"{assessment.Strikes} of {rule.StrikeLimit} strikes recorded.";

                assessment.WouldAct = false;
                assessment.ActionExplanation = holdReason ?? (!assessment.Eligible ? "The rule threshold has not been reached."
                    : !_config.HygieneActionsEnabled ? "Automatic actions are disabled by the global Hygiene gate."
                    : assessment.ReasonCode == "download-warning" && rule?.WarningCleanupEnabled != true
                        ? "Automatic cleanup for download warnings is not enabled on this rule."
                    : assessment.ReasonCode == "download-warning" && item.Protocol != DownloadProtocol.Torrent && !item.DownloadClientCanBeRemoved
                        ? "The download client has not marked this job as removable."
                    : assessment.ReasonCode is not ("client-failed" or "import-blocked" or "download-warning" or "download-stalled" or "download-slow" or "download-unstable" or "download-metadata")
                        ? "This reason is monitor-only and requires manual review."
                    : (assessment.ReasonCode is "download-stalled" or "download-slow" or "download-unstable" or "download-metadata") && item.Protocol != DownloadProtocol.Torrent
                        ? "Automatic stalled, slow, and metadata cleanup is available only for torrent downloads."
                    : item.DownloadClientId <= 0 || string.IsNullOrWhiteSpace(item.DownloadId)
                        ? "This item is not a tracked download-client item."
                    : !HygieneDownloadIdentity.HasContent(item.RemoteRelease) && !_config.HygieneProcessUnmappedQueueEnabled
                        ? "The media identity is unknown. Enable processing downloads without a media match to act on this client job."
                    : TorrentHold(item, rule)
                        ? "Automatic actions are held for private or unverified torrent releases."
                    : assessment.ActionMode == "keep" && !HygieneDownloadIdentity.HasContent(item.RemoteRelease)
                        ? "Keeping a client job while removing it from the queue requires a media match for blocklisting."
                    : assessment.ActionMode == "category" &&
                      (!item.DownloadClientHasPostImportCategory || assessment.Kind == null)
                        ? "The download client has no configured post-import category."
                    : SetWouldAct(assessment));

                if (assessment.WouldAct)
                {
                    if (!HygieneDownloadIdentity.HasContent(item.RemoteRelease))
                    {
                        assessment.ActionExplanation += " No media identity is available for blocklisting or replacement search.";
                    }

                    var completed = _actions.FindLatest(item.DownloadClientId, item.DownloadId, assessment.ReasonCode);
                    if (completed?.Status == "completed")
                    {
                        if (HygieneActionOccurrence.WasGrabbedAgain(completed, _history.GetLatestGrab(item.DownloadId)))
                        {
                            assessment.ActionExplanation = "The same torrent hash was grabbed again after cleanup. The executor will remove this new occurrence and skip another replacement search to prevent a repeat loop.";
                        }
                        else
                        {
                            assessment.WouldAct = false;
                            assessment.ActionExplanation = "Cleanup was already completed for this download ID. Check whether the client job remained after removal; automatic cleanup will resume if a new grab of this hash is recorded.";
                        }
                    }
                }
            }

            return assessments;
        }

        private static bool TorrentHold(NzbDrone.Core.Queue.Queue item, HygieneRule rule)
        {
            if (item.Protocol != DownloadProtocol.Torrent)
            {
                return false;
            }

            var privacy = HygieneDownloadIdentity.Privacy(item);
            return privacy == null || (privacy != IndexerPrivacy.Public &&
                   rule?.PrivateTorrentAction is not ("remove" or "category" or "keep"));
        }

        private static string ActionMode(NzbDrone.Core.Queue.Queue item, HygieneRule rule)
        {
            if (item.Protocol == DownloadProtocol.Torrent &&
                HygieneDownloadIdentity.Privacy(item) is IndexerPrivacy.Private or IndexerPrivacy.SemiPrivate)
            {
                return rule?.PrivateTorrentAction is "category" or "keep" ? rule.PrivateTorrentAction : "remove";
            }

            return rule?.ChangeCategoryInsteadOfRemoval == true ? "category" : "remove";
        }

        private static string SetWouldAct(HygieneQueueAssessment assessment)
        {
            assessment.WouldAct = true;
            if (assessment.ActionMode == "category")
            {
                assessment.ActionExplanation = "The scoped rule is eligible; the executor will change the client job to its configured post-import category and keep it in the client.";
                return assessment.ActionExplanation;
            }

            var fileAction = assessment.DeleteFilesOnFailure
                ? "delete its source files"
                : "keep its source files";
            var searchAction = assessment.SearchForReplacement
                ? "request a replacement search if failed-download settings allow it"
                : "skip the replacement search";
            if (assessment.ActionMode == "keep")
            {
                return $"The scoped rule is eligible; the executor will keep the torrent and its files in the client, remove it from Plattarr's queue, blocklist the release, and {searchAction}.";
            }

            assessment.ActionExplanation = $"The scoped rule is eligible; the executor will remove the client job, {fileAction}, blocklist the release, and {searchAction}.";
            return assessment.ActionExplanation;
        }
    }
}
