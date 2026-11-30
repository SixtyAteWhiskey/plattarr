using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneEventServiceFixture : DbTest
    {
        private HygieneEventRepository _repository;
        private HygieneEventService _service;
        private Mock<INotification> _provider;

        [SetUp]
        public void SetUp()
        {
            _repository = Mocker.Resolve<HygieneEventRepository>();
            Mocker.SetConstant<IHygieneEventRepository>(_repository);
            _provider = new Mock<INotification>();
            _provider.SetupGet(item => item.Definition).Returns(new NotificationDefinition { Id = 10 });
            Mocker.GetMock<INotificationFactory>().Setup(item => item.OnHygieneEnabled(It.IsAny<string>())).Returns(new List<INotification>());
            _service = Mocker.Resolve<HygieneEventService>();
        }

        [Test]
        public void duplicate_observations_produce_one_durable_event_without_persisting_the_source_identity()
        {
            var original = Entry("private-fixture-id");
            _service.Record(original);
            _service.Record(original);
            _service.Record(Entry("private-fixture-id"));
            var entry = _repository.All().Should().ContainSingle().Which;
            entry.DeduplicationKey.Should().HaveLength(64).And.NotContain("private-fixture");
            entry.NotificationStatus.Should().Be("skipped");
            _service.Aggregate(24, false).Should().ContainSingle().Which.Events.Should().Be(1);
        }

        [Test]
        public void statistics_filter_time_and_dry_runs_in_the_database()
        {
            _service.Record(Entry("live"));
            var dry = Entry("dry");
            dry.DryRun = true;
            _service.Record(dry);
            var older = Entry("older");
            older.OccurredAt = DateTime.UtcNow.AddDays(-3);
            _service.Record(older);
            _service.Aggregate(24, false).Sum(item => item.Events).Should().Be(1);
            _service.Aggregate(24, true).Sum(item => item.Events).Should().Be(2);
            _service.Aggregate(168, true).Sum(item => item.Events).Should().Be(3);
            var page = _service.Recent(0, 2);
            page.Should().HaveCount(2);
            _service.Recent(page.Last().Id, 2).Should().ContainSingle();
        }

        [Test]
        public void selected_notification_is_sent_once_and_dry_run_is_silent()
        {
            Mocker.GetMock<INotificationFactory>().Setup(item => item.OnHygieneEnabled("StalledStrike")).Returns(new List<INotification> { _provider.Object });
            _service.Record(Entry("one"));
            var entry = _repository.All().Single();
            _service.HandleAsync(new HygieneEventRecorded { Id = entry.Id });
            _service.HandleAsync(new HygieneEventRecorded { Id = entry.Id });
            _provider.Verify(item => item.OnHygiene(It.Is<HygieneNotificationMessage>(message => !message.Message.Contains("private") && message.EventId == entry.Id)), Times.Once);
            _repository.Get(entry.Id).NotificationStatus.Should().Be("sent");
            var dry = Entry("dry");
            dry.DryRun = true;
            _service.Record(dry);
            _repository.All().Single(item => item.DryRun).NotificationStatus.Should().Be("skipped");
        }

        [Test]
        public void interrupted_delivery_is_visible_and_never_blindly_resent()
        {
            Mocker.GetMock<INotificationFactory>().Setup(item => item.OnHygieneEnabled("StalledStrike")).Returns(new List<INotification> { _provider.Object });
            _service.Record(Entry("interrupted"));
            var entry = _repository.All().Single();
            entry.NotificationStatus = "sending";
            _repository.Update(entry);
            _service.Handle(new ApplicationStartedEvent());
            _service.HandleAsync(new HygieneEventRecorded { Id = entry.Id });
            _repository.Get(entry.Id).NotificationStatus.Should().Be("ambiguous");
            _provider.Verify(item => item.OnHygiene(It.IsAny<HygieneNotificationMessage>()), Times.Never);
        }

        [Test]
        public void routine_run_filter_keeps_failures_visible_and_does_not_change_statistics()
        {
            var routine = Entry("routine");
            routine.EventType = "JobCompleted";
            var failure = Entry("failure");
            failure.EventType = "JobFailed";
            _service.Record(routine);
            _service.Record(failure);
            _service.Recent().Should().ContainSingle().Which.EventType.Should().Be("JobFailed");
            _service.Recent(includeJobs: true).Should().HaveCount(2);
            _service.Aggregate(24, false).Sum(item => item.Events).Should().Be(2);
        }

        [Test]
        public void one_failed_provider_does_not_block_the_next_or_repeat_successful_deliveries()
        {
            var failed = new Mock<INotification>();
            failed.SetupGet(item => item.Definition).Returns(new NotificationDefinition { Id = 11 });
            failed.Setup(item => item.OnHygiene(It.IsAny<HygieneNotificationMessage>())).Throws(new InvalidOperationException("private-fixture-error"));
            Mocker.GetMock<INotificationFactory>().Setup(item => item.OnHygieneEnabled("StalledStrike")).Returns(new List<INotification> { failed.Object, _provider.Object });
            _service.Record(Entry("partial-delivery"));
            var entry = _repository.All().Single();
            _service.HandleAsync(new HygieneEventRecorded { Id = entry.Id });
            _service.HandleAsync(new HygieneEventRecorded { Id = entry.Id });
            _repository.Get(entry.Id).NotificationStatus.Should().Be("failed");
            failed.Verify(item => item.OnHygiene(It.IsAny<HygieneNotificationMessage>()), Times.Once);
            _provider.Verify(item => item.OnHygiene(It.IsAny<HygieneNotificationMessage>()), Times.Once);
            NzbDrone.Test.Common.ExceptionVerification.ExpectedWarns(1);
        }

        private static HygieneEventEntry Entry(string key) => new()
        {
            DeduplicationKey = key, EventType = "StalledStrike", Reason = "download-stalled", MediaKind = 1
        };
    }
}
