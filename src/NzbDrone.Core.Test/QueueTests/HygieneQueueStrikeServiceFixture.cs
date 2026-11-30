using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Queue;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneQueueStrikeServiceFixture
    {
        [Test]
        public void network_outage_preserves_existing_strikes_without_observing_a_failure()
        {
            var states = new Mock<IHygieneQueueStateRepository>();
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>());
            var service = new HygieneQueueStrikeService(states.Object,
                new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()),
                new HygieneQueueEvaluator(),
                new Mock<IHygieneErrorRecoveryService>().Object,
                new Mock<IHygieneEventService>().Object);

            service.Observe(new[]
            {
                new QueueItem
                {
                    DownloadClientId = 4, DownloadId = "hash", Status = QueueStatus.Failed,
                    DownloadClientNetworkUnavailable = true
                }
            });

            states.Verify(x => x.FindByIdentities(It.Is<IEnumerable<(int, string)>>(ids => !ids.Any())), Times.Once);
            states.Verify(x => x.Insert(It.IsAny<HygieneQueueState>()), Times.Never);
            states.Verify(x => x.Update(It.IsAny<HygieneQueueState>()), Times.Never);
        }

        [Test]
        public void force_import_request_holds_existing_strikes_without_updating_state()
        {
            var states = new Mock<IHygieneQueueStateRepository>();
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { ReasonCode = "import-blocked", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 }
            });
            var service = new HygieneQueueStrikeService(states.Object,
                new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()),
                new HygieneQueueEvaluator(),
                new Mock<IHygieneErrorRecoveryService>().Object,
                new Mock<IHygieneEventService>().Object);

            service.Observe(new[]
            {
                new QueueItem
                {
                    DownloadClientId = 4,
                    DownloadId = "hash",
                    Status = QueueStatus.Completed,
                    HygieneImportRescueStatus = "requested"
                }
            });

            states.Verify(x => x.FindByIdentities(It.Is<IEnumerable<(int, string)>>(ids => !ids.Any())), Times.Once);
            states.Verify(x => x.Insert(It.IsAny<HygieneQueueState>()), Times.Never);
            states.Verify(x => x.Update(It.IsAny<HygieneQueueState>()), Times.Never);
        }

        [Test]
        public void ignored_download_does_not_gain_a_strike()
        {
            var states = new Mock<IHygieneQueueStateRepository>();
            HygieneQueueState saved = null;
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>()))
                .Returns(Array.Empty<HygieneQueueState>());
            states.Setup(x => x.Insert(It.IsAny<HygieneQueueState>()))
                .Returns((HygieneQueueState state) => saved = state);
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { ReasonCode = "client-failed", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5, IgnoredDownloads = "safe-client" }
            });
            var service = new HygieneQueueStrikeService(
                states.Object,
                new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()),
                new HygieneQueueEvaluator(),
                new Mock<IHygieneErrorRecoveryService>().Object,
                new Mock<IHygieneEventService>().Object);

            service.Observe(new[]
            {
                new QueueItem { DownloadClientId = 4, DownloadId = "hash", DownloadClient = "safe-client", Status = QueueStatus.Failed }
            });

            saved.Strikes.Should().Be(0);
            saved.ReasonCode.Should().Be("ignored");
        }

        [Test]
        public void should_not_accumulate_strikes_until_a_matching_rule_is_enabled()
        {
            var savedStates = new List<HygieneQueueState>();
            var savedRules = new List<HygieneRule>();
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>()))
                .Returns((IEnumerable<(int, string)> identities) =>
                    savedStates.Where(state => identities.Contains((state.DownloadClientId, state.DownloadId))).ToList());
            states.Setup(x => x.DeleteExpired(It.IsAny<DateTime>()))
                .Callback((DateTime cutoff) => savedStates.RemoveAll(state => state.LastSeenAt < cutoff));
            states.Setup(x => x.Insert(It.IsAny<HygieneQueueState>()))
                .Returns((HygieneQueueState state) =>
                {
                    savedStates.Add(state);
                    return state;
                });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(() => savedRules);
            var service = new HygieneQueueStrikeService(states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), new HygieneQueueEvaluator(), new Mock<IHygieneErrorRecoveryService>().Object, new Mock<IHygieneEventService>().Object);
            var item = new QueueItem
            {
                DownloadClientId = 4,
                DownloadId = "isolated-test",
                Status = QueueStatus.Failed,
                SizeLeft = 100
            };

            service.Observe(new[] { item });

            savedStates.Should().ContainSingle().Which.Strikes.Should().Be(0);

            savedRules.Add(new HygieneRule
            {
                ReasonCode = "client-failed",
                Enabled = true,
                StrikeLimit = 3,
                StrikeIntervalMinutes = 5
            });

            service.Observe(new[] { item });

            savedStates.Should().ContainSingle().Which.Strikes.Should().Be(1);
        }

        [Test]
        public void should_refresh_queued_state_and_retire_only_expired_absent_states()
        {
            var savedStates = new List<HygieneQueueState>
            {
                new() { Id = 1, DownloadClientId = 4, DownloadId = "queued", LastSeenAt = DateTime.UtcNow.AddDays(-31) },
                new() { Id = 2, DownloadClientId = 4, DownloadId = "expired", LastSeenAt = DateTime.UtcNow.AddDays(-31) },
                new() { Id = 3, DownloadClientId = 4, DownloadId = "recent", LastSeenAt = DateTime.UtcNow.AddDays(-1) }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>()))
                .Returns((IEnumerable<(int, string)> identities) =>
                    savedStates.Where(state => identities.Contains((state.DownloadClientId, state.DownloadId))).ToList());
            states.Setup(x => x.DeleteExpired(It.IsAny<DateTime>()))
                .Callback((DateTime cutoff) => savedStates.RemoveAll(state => state.LastSeenAt < cutoff));
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>());
            var service = new HygieneQueueStrikeService(states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), new HygieneQueueEvaluator(), new Mock<IHygieneErrorRecoveryService>().Object, new Mock<IHygieneEventService>().Object);

            service.Observe(new[] { new QueueItem { DownloadClientId = 4, DownloadId = "queued", Status = QueueStatus.Failed, SizeLeft = 100 } });

            savedStates.Select(state => state.DownloadId).Should().BeEquivalentTo(new[] { "queued", "recent" });
            savedStates.Single(state => state.DownloadId == "queued").LastSeenAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
            states.Verify(x => x.All(), Times.Never);
            states.Verify(x => x.DeleteExpired(It.IsAny<DateTime>()), Times.Once);
        }
    }
}
