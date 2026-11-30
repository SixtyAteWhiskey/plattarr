using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneSearchCycleFixture
    {
        private const string Scope = "movies-missing";
        private HygieneSearchTestHarness _harness;
        private DateTime _now;

        [SetUp]
        public void Setup()
        {
            _harness = new HygieneSearchTestHarness();
            _now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        }

        private List<HygieneSearchCandidate> Candidates(params int[] ids) => ids.Select(id => new HygieneSearchCandidate
        {
            Key = "movie:" + id, ItemId = id, Monitored = true, Eligible = true, Added = _now.AddYears(-1)
        }).ToList();

        [Test]
        public void preview_and_execution_agree_without_preview_writes()
        {
            var preview = _harness.Service.Preview(Scope, Candidates(1, 2, 3), _now);
            _harness.Cycles.Should().BeEmpty();
            _harness.States.Should().BeEmpty();
            _harness.Policies.Should().BeEmpty();
            var reservation = _harness.Service.Begin(Scope, Candidates(1, 2, 3), _now);
            reservation.Candidate.Key.Should().Be(preview.Next[0].Key);
            _harness.States.Should().ContainSingle().Which.Reservation.Should().Be(reservation.Token);
        }

        [Test]
        public void reservations_block_overlap_and_are_not_replayed_after_restart()
        {
            var first = _harness.Service.Begin(Scope, Candidates(1, 2), _now);
            _harness.Service.Begin(Scope, Candidates(1, 2), _now).PauseReason.Should().Be("search-in-progress");
            _harness.Service.Handle(new ApplicationStartedEvent());
            _harness.States.Single().Outcome.Should().Be("interrupted");
            _harness.States.Single().NoGrabCount.Should().Be(0);
            var next = _harness.Service.Begin(Scope, Candidates(1, 2), _now);
            next.Candidate.Key.Should().NotBe(first.Candidate.Key);
        }

        [Test]
        public void completed_cycle_waits_from_its_start_and_emits_one_event()
        {
            var first = _harness.Service.Begin(Scope, Candidates(1), _now);
            _harness.Service.Complete(first, 0, false, _now.AddMinutes(1));
            _harness.Service.Begin(Scope, Candidates(1), _now.AddHours(2)).PauseReason.Should().Be("minimum-cycle-time");
            _harness.Service.Begin(Scope, Candidates(1), _now.AddHours(3)).PauseReason.Should().Be("minimum-cycle-time");
            _harness.Events.Verify(events => events.PublishEvent(It.IsAny<HygieneSearchCycleCompletedEvent>()), Times.Once());
            var next = _harness.Service.Begin(Scope, Candidates(1), _now.AddDays(1));
            next.Candidate.Should().NotBeNull();
            _harness.Cycles.Single().Number.Should().Be(2);
            _harness.Cycles.Single().PreviousDurationSeconds.Should().Be(7200);
        }

        [Test]
        public void dry_run_never_moves_the_live_cycle_or_counts_a_miss()
        {
            var dry = _harness.Service.Begin(Scope, Candidates(1), _now, true);
            _harness.Service.Complete(dry, 0, false, _now, true);
            _harness.States.Single().Outcome.Should().Be("dry-run");
            _harness.States.Single().NoGrabCount.Should().Be(0);
            _harness.Service.Preview(Scope, Candidates(1), _now).Searched.Should().Be(0);
            _harness.Service.Begin(Scope, Candidates(1), _now).Candidate.Should().NotBeNull();
            _harness.Cycles.Should().HaveCount(2);
        }

        [Test]
        public void reset_requires_a_completed_attempt_and_preserves_rest_history()
        {
            Action empty = () => _harness.Service.Reset(Scope, _now);
            empty.Should().Throw<ArgumentException>();
            var first = _harness.Service.Begin(Scope, Candidates(1), _now);
            Action active = () => _harness.Service.Reset(Scope, _now);
            active.Should().Throw<ArgumentException>();
            _harness.Service.Complete(first, 0, false, _now);
            _harness.Service.Reset(Scope, _now.AddMinutes(1));
            _harness.Cycles.Single().Number.Should().Be(2);
            _harness.States.Single().NoGrabCount.Should().Be(1);
            _harness.Service.Begin(Scope, Candidates(1), _now.AddMinutes(1)).Candidate.Should().NotBeNull();
        }

        [Test]
        public void failed_searches_do_not_increment_or_clear_misses_and_grabs_reset_them()
        {
            var first = _harness.Service.Begin(Scope, Candidates(1), _now);
            _harness.Service.Complete(first, 0, false, _now);
            _harness.Service.Reset(Scope, _now);
            var failed = _harness.Service.Begin(Scope, Candidates(1), _now);
            _harness.Service.Complete(failed, 0, true, _now);
            _harness.States.Single().NoGrabCount.Should().Be(1);
            _harness.Service.Reset(Scope, _now);
            var grabbed = _harness.Service.Begin(Scope, Candidates(1), _now);
            _harness.Service.Complete(grabbed, 1, false, _now);
            _harness.States.Single().NoGrabCount.Should().Be(0);
        }

        [Test]
        public void three_misses_rest_one_cycle_and_further_misses_double_to_eight()
        {
            _harness.Policies.Add(new HygieneSearchPolicy { Scope = Scope, RestNoGrabItems = true, MinimumCycleHours = 24 });
            for (var i = 0; i < 3; i++)
            {
                var attempt = _harness.Service.Begin(Scope, Candidates(1), _now);
                _harness.Service.Complete(attempt, 0, false, _now);
                _harness.Service.Reset(Scope, _now);
            }

            var preview = _harness.Service.Preview(Scope, Candidates(1), _now);
            preview.Resting.Should().Be(1);
            preview.Remaining.Should().Be(0);
            var recentlySearched = Candidates(1);
            recentlySearched[0].LastSearchTime = _now;
            _harness.Service.Preview(Scope, recentlySearched, _now).Resting.Should().Be(1);
            _harness.Service.Begin(Scope, Candidates(1), _now).Candidate.Should().BeNull();
            var fourth = _harness.Service.Begin(Scope, Candidates(1), _now.AddDays(1));
            fourth.Candidate.Should().NotBeNull();
            _harness.Service.Complete(fourth, 0, false, _now.AddDays(1));
            var state = _harness.States.Single();
            state.RestUntilCycle.Should().Be(state.LastCycle + 3);
            state.NoGrabCount = 12;
            _harness.Service.Reset(Scope, _now.AddDays(31));
            var later = _harness.Service.Begin(Scope, Candidates(1), _now.AddDays(31));
            _harness.Service.Complete(later, 0, false, _now.AddDays(31));
            state.RestUntilCycle.Should().Be(state.LastCycle + 9);
        }

        [Test]
        public void enabling_rest_uses_misses_recorded_while_disabled_and_respects_days_cap()
        {
            for (var i = 0; i < 3; i++)
            {
                var attempt = _harness.Service.Begin(Scope, Candidates(1), _now);
                _harness.Service.Complete(attempt, 0, false, _now);
                _harness.Service.Reset(Scope, _now);
            }

            _harness.Policies.Add(new HygieneSearchPolicy { Scope = Scope, RestNoGrabItems = true });
            _harness.Service.Preview(Scope, Candidates(1), _now).Resting.Should().Be(1);
            _harness.Service.Preview(Scope, Candidates(1), _now.AddDays(30)).Resting.Should().Be(0);
        }

        [Test]
        public void queued_items_do_not_hold_cycle_completion()
        {
            var first = _harness.Service.Begin(Scope, Candidates(1), _now);
            _harness.Service.Complete(first, 1, false, _now);
            var candidates = Candidates(1, 2);
            candidates[1].Eligible = false;
            candidates[1].Reason = "in-queue";
            _harness.Service.Begin(Scope, candidates, _now).PauseReason.Should().Be("minimum-cycle-time");
            _harness.Cycles.Single().CompletedAt.Should().Be(_now);
        }
    }
}
