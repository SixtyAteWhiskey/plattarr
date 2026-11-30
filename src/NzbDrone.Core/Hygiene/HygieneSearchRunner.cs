using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneSearchRunner
    {
        HygieneSearchAttempt Run(string scope);
        HygieneSearchCyclePreview Preview(string scope, bool dryRun = false);
        List<HygieneSearchAttempt> History(int before = 0, int limit = 50, string scope = null, string contentKind = null);
    }

    public class HygieneSearchRunner : IHygieneSearchRunner, IHandle<ApplicationStartedEvent>
    {
        private readonly IHygieneEventService _activity;
        private readonly IConfigService _config;
        private readonly IHygieneSearchCycleService _cycles;
        private readonly IHygieneConnectivityService _connectivity;
        private readonly IHygieneSearchAttemptRepository _attempts;
        private readonly IQueueService _queue;
        private readonly IManageCommandQueue _commands;
        private readonly Dictionary<MediaKind, IHygieneSearchSource> _sources;
        private readonly Logger _logger;
        private readonly ISearchExecutionAudit _audit;

        public HygieneSearchRunner(IConfigService config, IHygieneSearchCycleService cycles, IHygieneConnectivityService connectivity, IHygieneSearchAttemptRepository attempts, IQueueService queue, IManageCommandQueue commands, IEnumerable<IHygieneSearchSource> sources, ISearchExecutionAudit audit, IHygieneEventService activity, Logger logger)
        {
            _config = config;
            _cycles = cycles;
            _connectivity = connectivity;
            _attempts = attempts;
            _queue = queue;
            _commands = commands;
            _sources = sources.ToDictionary(source => source.Kind);
            _logger = logger;
            _activity = activity;
            _audit = audit;
        }

        public HygieneSearchCyclePreview Preview(string scope, bool dryRun = false)
        {
            var policy = _cycles.Policy(scope);
            var now = DateTime.UtcNow;
            var source = _sources[HygieneSearchSettings.Kind(scope)];
            var preview = _cycles.Preview(scope, source.Candidates(policy, now), now, dryRun);
            preview.PauseReason = PauseReason(scope, policy) ?? preview.PauseReason;
            return preview;
        }

        public HygieneSearchAttempt Run(string scope)
        {
            var run = new HygieneSearchAttempt { Scope = scope, StartedAt = DateTime.UtcNow, DryRun = _config.HygieneSearchDryRun, Outcome = "disabled" };
            var source = _sources[HygieneSearchSettings.Kind(scope)];
            HygieneSearchReservation reservation = null;
            var searchStarted = false;
            var total = 0;
            var eligible = 0;
            try
            {
                var policy = _cycles.Policy(scope);
                run.Reason = PauseReason(scope, policy);
                if (run.Reason != null)
                {
                    run.Outcome = run.Reason is "disabled" or "search-disabled" ? "disabled" : "paused";
                    return run;
                }

                var candidates = source.Candidates(policy, run.StartedAt);
                total = candidates.Count;
                eligible = candidates.Count(candidate => HygieneSearchSelection.FilterReason(policy, candidate, run.StartedAt) == null);
                reservation = _cycles.Begin(scope, candidates, run.StartedAt, run.DryRun);
                if (reservation.Candidate == null)
                {
                    run.Reason = reservation.PauseReason;
                    run.Outcome = run.Reason == "no-candidate" ? "no-candidate" : "paused";
                    return run;
                }

                var candidate = reservation.Candidate;
                run.Key = candidate.Key;
                run.ItemId = candidate.ItemId;
                run.ParentId = candidate.ParentId;
                run.ParentTitle = candidate.ParentTitle;
                run.Title = candidate.Title;
                run.ContentKind = candidate.ContentKind;
                run.Outcome = "searching";
                run.Id = _attempts.Insert(run).Id;

                // Recheck gates at the side-effect boundary after candidate collection and
                // durable reservation. A paused attempt is not counted as a no-result search.
                run.Reason = PauseReason(scope, policy);
                if (run.Reason != null)
                {
                    run.Outcome = "paused";
                    _cycles.Complete(reservation, 0, true, DateTime.UtcNow, run.DryRun);
                    return run;
                }

                var currentPolicy = _cycles.Policy(scope);
                var boundaryTime = DateTime.UtcNow;
                var current = source.Candidates(currentPolicy, boundaryTime).SingleOrDefault(item => item.Key == candidate.Key);
                if (current == null || HygieneSearchSelection.FilterReason(currentPolicy, current, boundaryTime) != null ||
                    !current.ItemIds.OrderBy(id => id).SequenceEqual(candidate.ItemIds.OrderBy(id => id)) ||
                    HygieneSearchSelection.QuietHours(currentPolicy, boundaryTime, TimeZoneInfo.Local))
                {
                    run.Outcome = "paused";
                    run.Reason = "eligibility-changed";
                    _cycles.Complete(reservation, 0, true, boundaryTime, run.DryRun);
                    return run;
                }

                searchStarted = true;
                _activity.Record(new HygieneEventEntry
                {
                    DeduplicationKey = $"search:{run.Id}", EventType = "SearchTriggered", ReferenceId = run.Id,
                    MediaKind = (int)source.Kind, Reason = scope, DryRun = run.DryRun
                });
                var observed = run.DryRun ? new SearchExecutionResult() : _audit.Observe(() => source.Search(currentPolicy, current));
                run.Grabbed = observed.Grabbed;
                if (!run.DryRun && run.Grabbed == 0 && (observed.SuccessfulQueries == 0 || observed.FailedQueries > 0))
                {
                    run.Outcome = observed.FailedQueries > 0 ? "failed" : "paused";
                    run.Reason = observed.FailedQueries > 0 ? "indexer-search-failed" : "no-indexer-queried";
                    _cycles.Complete(reservation, 0, true, DateTime.UtcNow);
                    return run;
                }

                run.Outcome = run.DryRun ? "dry-run" : run.Grabbed > 0 ? "grabbed" : "no-grab";
                _cycles.Complete(reservation, run.Grabbed, false, DateTime.UtcNow, run.DryRun);
                return run;
            }
            catch (Exception)
            {
                run.Outcome = "failed";
                run.Reason = "search-failed";
                _cycles.Complete(reservation, 0, true, DateTime.UtcNow, run.DryRun);
                _logger.Warn("Scheduled {0} search failed; its cycle records an unsuccessful attempt, not a miss", scope);
                throw;
            }
            finally
            {
                run.EndedAt = DateTime.UtcNow;
                if (run.Id == 0)
                {
                    _attempts.Insert(run);
                }
                else
                {
                    _attempts.Update(run);
                }

                if (searchStarted)
                {
                    _activity.Record(new HygieneEventEntry
                    {
                        DeduplicationKey = $"search-result:{run.Id}", EventType = run.Outcome == "failed" ? "SearchFailed" : "SearchCompleted",
                        ReferenceId = run.Id, MediaKind = (int)source.Kind, Reason = scope, DryRun = run.DryRun
                    });
                    if (run.Grabbed > 0)
                    {
                        _activity.Record(new HygieneEventEntry
                        {
                            DeduplicationKey = $"search-grab:{run.Id}", EventType = "SearchItemGrabbed", ReferenceId = run.Id,
                            MediaKind = (int)source.Kind, Reason = scope, Count = run.Grabbed, Grabbed = run.Grabbed,
                            Upgrades = scope.EndsWith("-upgrades", StringComparison.Ordinal) ? run.Grabbed : 0, DryRun = run.DryRun
                        });
                    }
                }

                source.Record(run, total, eligible);
            }
        }

        public List<HygieneSearchAttempt> History(int before = 0, int limit = 50, string scope = null, string contentKind = null)
        {
            return _attempts.Recent(
                Math.Max(0, before),
                Math.Clamp(limit, 1, 100),
                string.IsNullOrEmpty(scope) ? null : scope,
                string.IsNullOrEmpty(contentKind) ? null : contentKind);
        }

        public void Handle(ApplicationStartedEvent message)
        {
            foreach (var attempt in _attempts.Interrupted())
            {
                attempt.Outcome = "interrupted";
                attempt.Reason = "Search outcome was not observed before restart";
                attempt.EndedAt = DateTime.UtcNow;
                _attempts.Update(attempt);
            }
        }

        private string PauseReason(string scope, HygieneSearchPolicy policy)
        {
            var schedule = HygieneSearchSettings.Read(_config, scope);
            if (!_config.HygieneSearchEnabled)
            {
                return "search-disabled";
            }

            if (!schedule.Enabled)
            {
                return "disabled";
            }

            if (_connectivity.IsUnavailable())
            {
                return "internet-unavailable";
            }

            if (_commands.All().Any(command => command.Body.IsReplacementSearch && command.Status is CommandStatus.Queued or CommandStatus.Started))
            {
                return "replacement-search-pending";
            }

            var kind = HygieneSearchSettings.Kind(scope);
            var active = _queue.GetQueue().Where(item => item.Kind == null || item.Kind == kind);
            if (policy.IgnoreStruckDownloads)
            {
                active = active.Where(item => !item.HygieneStruckOnLastObservation);
            }

            return ProactiveSearchPacing.PauseReason(true, ProactiveSearchPacing.ActiveDownloadCount(active), schedule.ActiveDownloadLimit);
        }
    }
}
