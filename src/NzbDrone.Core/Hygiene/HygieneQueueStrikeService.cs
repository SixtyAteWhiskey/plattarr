using System;
using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneQueueStrikeService
    {
        void Observe(IEnumerable<NzbDrone.Core.Queue.Queue> queue);
    }

    public class HygieneQueueStrikeService : IHygieneQueueStrikeService
    {
        private readonly IHygieneEventService _activity;
        private readonly IHygieneQueueStateRepository _states;
        private readonly IHygieneRuleService _rules;
        private readonly IHygieneQueueEvaluator _evaluator;
        private readonly IHygieneErrorRecoveryService _recovery;
        private readonly object _observeLock = new();

        public HygieneQueueStrikeService(IHygieneQueueStateRepository states, IHygieneRuleService rules, IHygieneQueueEvaluator evaluator, IHygieneErrorRecoveryService recovery, IHygieneEventService activity)
        {
            _states = states;
            _rules = rules;
            _evaluator = evaluator;
            _recovery = recovery;
            _activity = activity;
        }

        public void Observe(IEnumerable<NzbDrone.Core.Queue.Queue> queue)
        {
            lock (_observeLock)
            {
                ObserveSnapshot(queue);
            }
        }

        private void ObserveSnapshot(IEnumerable<NzbDrone.Core.Queue.Queue> queue)
        {
            var items = queue.Where(x => x.DownloadClientId > 0 && !string.IsNullOrWhiteSpace(x.DownloadId) &&
                !x.DownloadClientNetworkUnavailable && !x.HygieneInternetUnavailable && string.IsNullOrWhiteSpace(x.HygieneImportRescueStatus)).ToList();
            var assessments = _evaluator.Evaluate(items);
            var states = _states.FindByIdentities(items.Select(x => (x.DownloadClientId, x.DownloadId)))
                .ToDictionary(x => (x.DownloadClientId, x.DownloadId));
            var rules = _rules.All();
            var now = DateTime.UtcNow;

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var assessment = assessments[i];
                HygieneQueueSignalClassifier.Apply(item, assessment, rules, _rules);
                var key = (item.DownloadClientId, item.DownloadId);
                states.TryGetValue(key, out var state);
                var rule = HygieneRuleSafeguards.MatchForItem(rules, _rules, assessment.ReasonCode, (int?)assessment.Kind ?? 0, item);
                if (HygieneRuleSafeguards.HoldReason(item, rule, assessment.ReasonCode) != null)
                {
                    assessment.ReasonCode = "ignored";
                    assessment.NeedsAttention = false;
                }

                var unstableRule = HygieneRuleSafeguards.MatchForItem(rules, _rules, "download-unstable", (int?)assessment.Kind ?? 0, item);
                if (HygieneRuleSafeguards.HoldReason(item, unstableRule, "download-unstable") != null)
                {
                    unstableRule = null;
                }

                var interval = rule?.StrikeIntervalMinutes ?? 5;
                var isNew = state == null;
                var previousStrikes = state?.Strikes;
                var previousReason = state?.ReasonCode;
                var previousRuleId = state?.ConsecutiveRuleId;
                var previousSize = state?.RemainingSize;
                var previousProgressBaseline = state?.ProgressBaselineRemainingSize;
                var previousKind = state?.MediaKind;
                var previousSeenAt = state?.LastSeenAt;
                var previousUnstableStrikes = state?.UnstableStrikes;
                var previousUnstableRuleId = state?.UnstableRuleId;
                var previousUnstableStrikeAt = state?.LastUnstableStrikeAt;
                state = HygieneStrikeCalculator.Advance(
                    state,
                    assessment.ReasonCode,
                    assessment.NeedsAttention && rule?.Enabled == true,
                    (long)item.SizeLeft,
                    now,
                    interval,
                    rule?.ReasonCode == "download-slow" ? rule.ResetStrikesOnProgress : rule?.ResetStrikesOnProgress != false,
                    rule?.MinimumProgressToResetBytes ?? 0,
                    rule?.Enabled == true ? rule.Id : 0);
                HygieneUnstableStrikeCalculator.Advance(state, assessment.ReasonCode, unstableRule?.Enabled == true ? unstableRule.Id : 0, now, unstableRule?.StrikeIntervalMinutes ?? 5);
                state.DownloadClientId = item.DownloadClientId;
                state.DownloadId = item.DownloadId;
                state.MediaKind = (int?)assessment.Kind ?? 0;
                item.HygieneStruckOnLastObservation = state.Strikes > 0 &&
                    assessment.NeedsAttention && rule?.Enabled == true &&
                    state.ReasonCode is "download-stalled" or "download-slow" or "download-metadata" or "client-failed";

                if (isNew)
                {
                    _states.Insert(state);
                    states[key] = state;
                }
                else if (state.Strikes != previousStrikes || state.UnstableStrikes != previousUnstableStrikes ||
                         state.UnstableRuleId != previousUnstableRuleId ||
                         state.LastUnstableStrikeAt != previousUnstableStrikeAt || state.ReasonCode != previousReason ||
                         state.ConsecutiveRuleId != previousRuleId ||
                         state.RemainingSize != previousSize || state.ProgressBaselineRemainingSize != previousProgressBaseline || state.MediaKind != previousKind ||
                         now - previousSeenAt >= TimeSpan.FromMinutes(1))
                {
                    _states.Update(state);
                }

                if (state.Strikes > (previousStrikes ?? 0))
                {
                    var eventType = state.ReasonCode switch
                    {
                        "import-blocked" => "FailedImportStrike", "download-stalled" => "StalledStrike",
                        "download-slow" => rule?.MaximumDownloadHours > 0 && !(item.DownloadRateBytesPerSecond < rule.MinimumDownloadRateKiBps * 1024L) ? "SlowTimeStrike" : "SlowSpeedStrike",
                        "download-metadata" => "DownloadingMetadataStrike", "client-failed" => "ErroredStrike",
                        _ => "WarningStrike"
                    };
                    _activity.Record(new HygieneEventEntry
                    {
                        DeduplicationKey = $"strike:{item.DownloadClientId}:{item.DownloadId}:{state.LastStrikeAt:O}",
                        EventType = eventType, MediaKind = state.MediaKind, ReferenceId = rule?.Id ?? 0, Reason = state.ReasonCode
                    });
                    _recovery.OnStrike(item, rule, state);
                }

                if (state.UnstableStrikes > (previousUnstableStrikes ?? 0))
                {
                    _activity.Record(new HygieneEventEntry
                    {
                        DeduplicationKey = $"unstable:{item.DownloadClientId}:{item.DownloadId}:{state.LastUnstableStrikeAt:O}",
                        EventType = "UnstableStrike", MediaKind = state.MediaKind, ReferenceId = state.UnstableRuleId, Reason = "download-unstable"
                    });
                }

                if (previousStrikes > 0 && state.Strikes == 0 && (assessment.ReasonCode == "healthy" ||
                    (rule?.ResetStrikesOnProgress == true && previousSize > (long)item.SizeLeft)))
                {
                    _activity.Record(new HygieneEventEntry
                    {
                        DeduplicationKey = $"reset:{item.DownloadClientId}:{item.DownloadId}:{state.LastSeenAt:O}",
                        EventType = "StrikeReset", MediaKind = state.MediaKind, ReferenceId = rule?.Id ?? 0, Reason = "progress"
                    });
                }
            }

            _states.DeleteExpired(now.AddDays(-30));
        }
    }
}
