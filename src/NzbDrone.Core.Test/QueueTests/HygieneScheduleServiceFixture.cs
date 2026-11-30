using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneScheduleServiceFixture
    {
        private Mock<IConfigService> _config;
        private Mock<IManageCommandQueue> _commands;
        private HygieneScheduleService _service;
        private DateTime _now;

        [SetUp]
        public void Setup()
        {
            _now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
            _config = new Mock<IConfigService>();
            _config.SetupProperty(config => config.HygieneSchedules, "[]");
            _config.SetupProperty(config => config.HygieneCleanupEnabled, true);
            _config.SetupProperty(config => config.HygieneContentInspectionEnabled, true);
            _config.SetupProperty(config => config.HygieneExcludedFileNamesSyncEnabled, true);
            _config.Setup(config => config.SaveConfigDictionary(It.IsAny<Dictionary<string, object>>()))
                .Callback<Dictionary<string, object>>(values => _config.Object.HygieneSchedules = (string)values[nameof(IConfigService.HygieneSchedules)]);
            _commands = new Mock<IManageCommandQueue>();
            _service = new HygieneScheduleService(_config.Object, _commands.Object);
        }

        private List<HygieneScheduleRule> Rules(string scope = "queue", string mode = "interval", int seconds = 5, string cron = "0 0/5 * ? * * *") =>
            HygieneScheduleService.Scopes.Select(value => new HygieneScheduleRule
            {
                Scope = value, Mode = value == scope ? mode : "native", IntervalSeconds = seconds, Cron = cron
            }).ToList();

        [Test]
        public void defaults_preserve_native_timing_without_writing_configuration()
        {
            _service.Read().Should().HaveCount(4).And.OnlyContain(rule => rule.Mode == "native" && rule.NextRunUtc == null);
            _service.HasCustomSchedules.Should().BeFalse();
            _service.TryAcquire("queue", _now).Should().BeTrue();
            _service.EnqueueDue(_now);
            _commands.VerifyNoOtherCalls();
            _config.Object.HygieneSchedules.Should().Be("[]");
        }

        [Test]
        public void interval_claim_is_persisted_once_and_survives_a_new_service_instance()
        {
            _service.Save(Rules(), _now);
            _service.TryAcquire("queue", _now.AddSeconds(4)).Should().BeFalse();
            _service.TryAcquire("queue", _now.AddSeconds(5)).Should().BeTrue();
            new HygieneScheduleService(_config.Object, _commands.Object).TryAcquire("queue", _now.AddSeconds(5)).Should().BeFalse();
            _service.TryAcquire("queue", _now.AddSeconds(10)).Should().BeTrue();
        }

        [Test]
        public void concurrent_refreshes_cannot_claim_the_same_time_twice()
        {
            _service.Save(Rules(), _now);
            var claims = Enumerable.Range(0, 20).Select(_ => Task.Run(() => _service.TryAcquire("queue", _now.AddSeconds(5)))).ToArray();
            Task.WaitAll(claims);
            claims.Count(task => task.Result).Should().Be(1);
        }

        [Test]
        public void missed_times_coalesce_and_saving_unchanged_settings_keeps_progress()
        {
            _service.Save(Rules(), _now);
            _service.TryAcquire("queue", _now.AddDays(2)).Should().BeTrue();
            _service.TryAcquire("queue", _now.AddDays(2)).Should().BeFalse();
            _service.Save(Rules(), _now.AddDays(2).AddSeconds(2));
            _service.Read().Single(rule => rule.Scope == "queue").NextRunUtc.Should().Be(_now.AddDays(2).AddSeconds(5));
            _service.Save(Rules(seconds: 10), _now.AddDays(2).AddSeconds(2));
            _service.Read().Single(rule => rule.Scope == "queue").NextRunUtc.Should().Be(_now.AddDays(2).AddSeconds(12));
        }

        [TestCase("0/5 * * ? * * *", 5)]
        [TestCase("0 0/5 * ? * * *", 300)]
        [TestCase("0 0 13 ? * * *", 3600)]
        public void quartz_seconds_and_calendar_fields_produce_expected_utc_times(string cron, int seconds)
        {
            HygieneScheduleService.Next(new HygieneScheduleState { Mode = "cron", Scope = "queue", Cron = cron, LastRunUtc = _now }, TimeZoneInfo.Utc)
                .Should().Be(_now.AddSeconds(seconds));
        }

        [Test]
        public void calendar_times_use_the_explicit_server_zone()
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone("fixture-zone", TimeSpan.FromHours(2), "fixture", "fixture");
            var state = new HygieneScheduleState { Mode = "cron", Scope = "queue", Cron = "0 0 15 ? * * *", LastRunUtc = _now };
            HygieneScheduleService.Next(state, zone).Should().Be(_now.AddHours(1));
        }

        [Test]
        public void hashed_cron_fields_are_stable_across_reads()
        {
            var state = new HygieneScheduleState { Mode = "cron", Scope = "cleanup", Cron = "H H * ? * * *", LastRunUtc = _now };
            HygieneScheduleService.Validate(state);
            HygieneScheduleService.Next(state, TimeZoneInfo.Utc).Should().Be(HygieneScheduleService.Next(state, TimeZoneInfo.Utc));
        }

        [TestCase("interval", 0, "")]
        [TestCase("interval", 4, "")]
        [TestCase("interval", 604801, "")]
        [TestCase("unknown", 300, "")]
        [TestCase("cron", 300, "not cron")]
        [TestCase("cron", 300, "0 0 12 ? * * 2000")]
        public void invalid_schedules_are_rejected_before_any_setting_is_changed(string mode, int seconds, string cron)
        {
            FluentActions.Invoking(() => _service.Save(Rules(mode: mode, seconds: seconds, cron: cron), _now)).Should().Throw<ArgumentException>();
            _config.Object.HygieneSchedules.Should().Be("[]");
        }

        [Test]
        public void duplicate_or_missing_scopes_are_rejected()
        {
            var rules = Rules();
            rules[1].Scope = "queue";
            FluentActions.Invoking(() => _service.Save(rules, _now)).Should().Throw<ArgumentException>();
            FluentActions.Invoking(() => _service.Save(Rules().Take(3), _now)).Should().Throw<ArgumentException>();
        }

        [Test]
        public void disabled_features_never_dispatch_or_consume_their_schedule()
        {
            _service.Save(Rules("cleanup"), _now);
            _config.Object.HygieneCleanupEnabled = false;
            _service.HasCustomSchedules.Should().BeFalse();
            _service.EnqueueDue(_now.AddHours(1));
            _service.TryAcquire("cleanup", _now.AddHours(1)).Should().BeFalse();
            _commands.VerifyNoOtherCalls();
            _config.Object.HygieneCleanupEnabled = true;
            _service.TryAcquire("cleanup", _now.AddHours(1)).Should().BeTrue();
        }

        [Test]
        public void failed_refresh_dispatches_back_off_but_a_new_due_time_runs_normally()
        {
            _service.Save(Rules(), _now);
            _service.EnqueueDue(_now.AddSeconds(5));
            _service.EnqueueDue(_now.AddSeconds(6));
            _commands.Verify(manager => manager.Push(It.IsAny<RefreshMonitoredDownloadsCommand>(), CommandPriority.High, CommandTrigger.Scheduled), Times.Once());
            _service.EnqueueDue(_now.AddSeconds(35));
            _commands.Verify(manager => manager.Push(It.IsAny<RefreshMonitoredDownloadsCommand>(), CommandPriority.High, CommandTrigger.Scheduled), Times.Exactly(2));
            _service.TryAcquire("queue", _now.AddSeconds(35)).Should().BeTrue();
            _service.EnqueueDue(_now.AddSeconds(40));
            _commands.Verify(manager => manager.Push(It.IsAny<RefreshMonitoredDownloadsCommand>(), CommandPriority.High, CommandTrigger.Scheduled), Times.Exactly(3));
        }

        [Test]
        public void invalid_stored_schedules_hold_hygiene_without_stopping_other_native_tasks_and_can_be_repaired()
        {
            _config.Object.HygieneSchedules = "{invalid";
            _service.HasCustomSchedules.Should().BeFalse();
            _service.EnqueueDue(_now);
            _commands.VerifyNoOtherCalls();
            FluentActions.Invoking(() => _service.IsCustom("queue")).Should().Throw<Exception>();
            _service.Save(Rules(), _now);
            _service.HasCustomSchedules.Should().BeTrue();
        }
    }
}
