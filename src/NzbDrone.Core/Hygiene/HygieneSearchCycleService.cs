using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneSearchCycleService
    {
        HygieneSearchPolicy Policy(string scope);
        HygieneSearchPolicy Save(HygieneSearchPolicy policy);
        HygieneSearchCyclePreview Preview(string scope, List<HygieneSearchCandidate> candidates, DateTime now, bool dryRun = false);
        HygieneSearchReservation Begin(string scope, List<HygieneSearchCandidate> candidates, DateTime now, bool dryRun = false);
        void Complete(HygieneSearchReservation reservation, int grabbed, bool failed, DateTime now, bool dryRun = false);
        void Reset(string scope, DateTime now, bool dryRun = false);
    }

    public class HygieneSearchCycleCompletedEvent : IEvent
    {
        public string Scope { get; init; }
        public int Cycle { get; init; }
        public int Searched { get; init; }
        public int Grabbed { get; init; }
        public int Upgrades { get; init; }
        public bool DryRun { get; init; }
        public double DurationSeconds { get; init; }
    }

    public class HygieneSearchCycleService : IHygieneSearchCycleService, IHandle<ApplicationStartedEvent>
    {
        private readonly IHygieneSearchPolicyRepository _policies;
        private readonly IHygieneSearchCycleRepository _cycles;
        private readonly IHygieneSearchItemStateRepository _states;
        private readonly IEventAggregator _events;
        private readonly object _lock = new();

        public HygieneSearchCycleService(IHygieneSearchPolicyRepository policies, IHygieneSearchCycleRepository cycles, IHygieneSearchItemStateRepository states, IEventAggregator events)
        {
            _policies = policies;
            _cycles = cycles;
            _states = states;
            _events = events;
        }

        public HygieneSearchPolicy Policy(string scope)
        {
            ValidateScope(scope);
            return _policies.All().SingleOrDefault(item => item.Scope == scope) ?? new HygieneSearchPolicy { Scope = scope };
        }

        public HygieneSearchPolicy Save(HygieneSearchPolicy policy)
        {
            HygieneSearchSelection.Validate(policy);
            lock (_lock)
            {
                policy.Id = Policy(policy.Scope).Id;
                return policy.Id == 0 ? _policies.Insert(policy) : _policies.Update(policy);
            }
        }

        public HygieneSearchCyclePreview Preview(string scope, List<HygieneSearchCandidate> candidates, DateTime now, bool dryRun = false)
        {
            lock (_lock)
            {
                var policy = Policy(scope);
                var cycle = ReadCycle(StorageScope(scope, dryRun), now);
                var states = ReadStates(cycle.Scope);
                return Assess(policy, cycle, states, candidates, now);
            }
        }

        public HygieneSearchReservation Begin(string scope, List<HygieneSearchCandidate> candidates, DateTime now, bool dryRun = false)
        {
            lock (_lock)
            {
                var policy = Policy(scope);
                var cycle = ReadCycle(StorageScope(scope, dryRun), now);
                var states = ReadStates(cycle.Scope);
                var preview = Assess(policy, cycle, states, candidates, now);
                if (preview.PauseReason is "quiet-hours" or "search-in-progress")
                {
                    return new HygieneSearchReservation { Scope = cycle.Scope, PauseReason = preview.PauseReason };
                }

                if (preview.Remaining == 0 && (preview.Searched > 0 || preview.Resting > 0))
                {
                    if (cycle.CompletedAt == null)
                    {
                        cycle.CompletedAt = now;
                        SaveCycle(cycle);
                        _events.PublishEvent(new HygieneSearchCycleCompletedEvent
                        {
                            Scope = scope,
                            Cycle = cycle.Number,
                            Searched = preview.Searched,
                            Grabbed = states.Values.Count(state => state.LastCycle == cycle.Number && state.Outcome == "grabbed"),
                            Upgrades = scope.EndsWith("-upgrades", StringComparison.Ordinal) ? states.Values.Count(state => state.LastCycle == cycle.Number && state.Outcome == "grabbed") : 0,
                            DryRun = dryRun,
                            DurationSeconds = Math.Max(0, (now - cycle.StartedAt).TotalSeconds)
                        });
                    }

                    if (now >= cycle.StartedAt.AddHours(policy.MinimumCycleHours))
                    {
                        Advance(cycle, now);
                        SaveCycle(cycle);
                        preview = Assess(policy, cycle, states, candidates, now);
                    }
                }

                if (preview.Next.Count == 0 || preview.PauseReason != null)
                {
                    return new HygieneSearchReservation { Scope = cycle.Scope, PauseReason = preview.PauseReason ?? "no-candidate" };
                }

                var candidate = preview.Next[0];
                var state = states.GetValueOrDefault(candidate.Key) ?? new HygieneSearchItemState { Scope = cycle.Scope, Key = candidate.Key };
                state.LastCycle = cycle.Number;
                state.LastAttemptAt = now;
                state.Outcome = "searching";
                state.Reservation = Guid.NewGuid().ToString("N");
                SaveState(state);
                cycle.LastAttemptAt = now;
                SaveCycle(cycle);
                return new HygieneSearchReservation { Scope = cycle.Scope, Token = state.Reservation, Candidate = candidate };
            }
        }

        public void Complete(HygieneSearchReservation reservation, int grabbed, bool failed, DateTime now, bool dryRun = false)
        {
            if (reservation?.Token == null)
            {
                return;
            }

            lock (_lock)
            {
                var state = _states.All().SingleOrDefault(item => item.Scope == reservation.Scope && item.Reservation == reservation.Token);
                if (state == null)
                {
                    return;
                }

                state.Reservation = null;
                state.Outcome = failed ? "failed" : dryRun ? "dry-run" : grabbed > 0 ? "grabbed" : "no-grab";
                if (!failed && !dryRun)
                {
                    if (grabbed > 0)
                    {
                        state.NoGrabCount = 0;
                        state.RestUntilCycle = 0;
                        state.RestUntilAt = null;
                    }
                    else
                    {
                        state.NoGrabCount = Math.Min(1000000, state.NoGrabCount + 1);
                        if (state.NoGrabCount >= 3)
                        {
                            var policy = Policy(reservation.Scope);
                            var restCycles = 1 << Math.Min(3, state.NoGrabCount - 3);
                            state.RestUntilCycle = state.LastCycle + restCycles + 1;
                            state.RestUntilAt = now.AddDays(policy.MaxRestDays);
                        }
                    }
                }

                SaveState(state);
            }
        }

        public void Reset(string scope, DateTime now, bool dryRun = false)
        {
            ValidateScope(scope);
            lock (_lock)
            {
                var cycle = ReadCycle(StorageScope(scope, dryRun), now);
                var states = ReadStates(cycle.Scope).Values;
                if (states.Any(item => item.Reservation != null))
                {
                    throw new ArgumentException("Wait for the current search to finish before resetting this cycle.");
                }

                if (!states.Any(item => item.LastCycle == cycle.Number))
                {
                    throw new ArgumentException("The cycle must search an item before it can be reset.");
                }

                Advance(cycle, now);
                SaveCycle(cycle);
            }
        }

        public void Handle(ApplicationStartedEvent message)
        {
            lock (_lock)
            {
                foreach (var state in _states.All().Where(item => item.Reservation != null))
                {
                    // A provider may have accepted the search before shutdown. Keep the unit
                    // visited for this cycle, without treating an unknown outcome as a miss.
                    state.Reservation = null;
                    state.Outcome = "interrupted";
                    SaveState(state);
                }
            }
        }

        private static HygieneSearchCyclePreview Assess(HygieneSearchPolicy policy, HygieneSearchCycle cycle, Dictionary<string, HygieneSearchItemState> states, List<HygieneSearchCandidate> candidates, DateTime now)
        {
            var preview = new HygieneSearchCyclePreview
            {
                Scope = policy.Scope,
                HasStarted = cycle.Id != 0,
                Cycle = cycle.Number,
                StartedAt = cycle.StartedAt,
                PreviousDurationSeconds = cycle.PreviousDurationSeconds,
                Searched = states.Values.Count(item => item.LastCycle == cycle.Number),
                PauseReason = states.Values.Any(item => item.Reservation != null) ? "search-in-progress" :
                    HygieneSearchSelection.QuietHours(policy, now, TimeZoneInfo.Local) ? "quiet-hours" : null
            };
            var remaining = new List<HygieneSearchCandidate>();
            foreach (var candidate in candidates)
            {
                var reason = HygieneSearchSelection.FilterReason(policy, candidate, now);
                var state = states.GetValueOrDefault(candidate.Key);
                if (reason is null or "searched-recently" && state != null)
                {
                    if (state.LastCycle == cycle.Number)
                    {
                        reason = "searched-this-cycle";
                    }
                    else if (policy.RestNoGrabItems && state.RestUntilCycle > cycle.Number && state.RestUntilAt > now)
                    {
                        reason = "resting";
                        preview.Resting++;
                    }
                }

                if (reason == null)
                {
                    remaining.Add(candidate);
                }
                else
                {
                    // Candidate lists belong to this read. Never mutate a native library model.
                    candidate.Reason = reason;
                    preview.Excluded.Add(candidate);
                }
            }

            preview.Remaining = remaining.Count;
            preview.Next = HygieneSearchSelection.Order(remaining, policy, cycle.Seed, now);
            if (remaining.Count == 0 && (preview.Searched > 0 || preview.Resting > 0))
            {
                preview.NextCycleAt = cycle.StartedAt.AddHours(policy.MinimumCycleHours);
                preview.PauseReason ??= now < preview.NextCycleAt ? "minimum-cycle-time" : "cycle-complete";
            }

            if (remaining.Count == 0)
            {
                preview.PauseReason ??= "no-candidate";
            }

            return preview;
        }

        private HygieneSearchCycle ReadCycle(string scope, DateTime now)
        {
            return _cycles.All().SingleOrDefault(item => item.Scope == scope) ?? new HygieneSearchCycle
            {
                Scope = scope, StartedAt = now, Seed = scope + ":1"
            };
        }

        private Dictionary<string, HygieneSearchItemState> ReadStates(string scope)
        {
            return _states.All().Where(item => item.Scope == scope).ToDictionary(item => item.Key);
        }

        private void SaveCycle(HygieneSearchCycle cycle)
        {
            if (cycle.Id == 0)
            {
                cycle.Id = _cycles.Insert(cycle).Id;
            }
            else
            {
                _cycles.Update(cycle);
            }
        }

        private void SaveState(HygieneSearchItemState state)
        {
            if (state.Id == 0)
            {
                state.Id = _states.Insert(state).Id;
            }
            else
            {
                _states.Update(state);
            }
        }

        private static void Advance(HygieneSearchCycle cycle, DateTime now)
        {
            cycle.PreviousDurationSeconds = Math.Max(0, ((cycle.CompletedAt ?? now) - cycle.StartedAt).TotalSeconds);
            cycle.Number++;
            cycle.StartedAt = now;
            cycle.CompletedAt = null;
            cycle.Seed = cycle.Scope + ":" + cycle.Number;
        }

        private static string StorageScope(string scope, bool dryRun) => dryRun ? scope + ":dry-run" : scope;

        private static void ValidateScope(string scope)
        {
            if (!HygieneSearchSelection.Scopes.Contains(scope))
            {
                throw new ArgumentException("Choose a Movies, TV, or Music search scope.");
            }
        }
    }
}
