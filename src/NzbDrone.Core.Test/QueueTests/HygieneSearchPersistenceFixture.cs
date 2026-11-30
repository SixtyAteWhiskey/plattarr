using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneSearchPersistenceFixture : DbTest
    {
        [Test]
        public void real_repositories_preserve_policy_reservation_cycle_and_observed_outcome()
        {
            var policies = Mocker.Resolve<HygieneSearchPolicyRepository>();
            var cycles = Mocker.Resolve<HygieneSearchCycleRepository>();
            var states = Mocker.Resolve<HygieneSearchItemStateRepository>();
            var attempts = Mocker.Resolve<HygieneSearchAttemptRepository>();
            Mocker.SetConstant<IHygieneSearchPolicyRepository>(policies);
            Mocker.SetConstant<IHygieneSearchCycleRepository>(cycles);
            Mocker.SetConstant<IHygieneSearchItemStateRepository>(states);
            var service = Mocker.Resolve<HygieneSearchCycleService>();
            var now = DateTime.UtcNow;
            service.Save(new HygieneSearchPolicy { Scope = "tv-upgrades", UseCustomFormatScore = true, RestNoGrabItems = true });
            var candidate = new HygieneSearchCandidate { Key = "episode:42", ItemId = 42, Monitored = true, Eligible = true, Title = "Fixture episode" };
            var reservation = service.Begin("tv-upgrades", new List<HygieneSearchCandidate> { candidate }, now);
            states.All().Single().Reservation.Should().Be(reservation.Token);
            cycles.All().Single().Number.Should().Be(1);
            var attempt = attempts.Insert(new HygieneSearchAttempt
            {
                Scope = "tv-upgrades", Key = candidate.Key, ItemId = 42, ParentId = 1,
                ParentTitle = "Fixture series", Title = candidate.Title, ContentKind = "Standard", Outcome = "searching", StartedAt = now
            });
            service.Complete(reservation, 1, false, now.AddSeconds(1));
            attempt.Outcome = "grabbed";
            attempt.Grabbed = 1;
            attempt.EndedAt = now.AddSeconds(1);
            attempts.Update(attempt);
            attempts.All().Single().Should().BeEquivalentTo(attempt);
            attempts.Recent(0, 1, "tv-upgrades", "Standard").Should().ContainSingle().Which.Id.Should().Be(attempt.Id);
            attempts.Recent(attempt.Id, 1, null, null).Should().BeEmpty();
            attempts.Recent(0, 1, "movies-missing", null).Should().BeEmpty();
            attempts.Interrupted().Should().BeEmpty();
            states.All().Single().Outcome.Should().Be("grabbed");
            states.All().Single().Reservation.Should().BeNull();
            service.Policy("tv-upgrades").UseCustomFormatScore.Should().BeTrue();
            service.Preview("tv-upgrades", new List<HygieneSearchCandidate> { candidate }, now).Searched.Should().Be(1);
        }
    }
}
