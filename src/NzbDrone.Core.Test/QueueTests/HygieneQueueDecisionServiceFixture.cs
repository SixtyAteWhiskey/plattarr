using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Queue;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneQueueDecisionServiceFixture
    {
        [Test]
        public void ignored_category_holds_an_otherwise_eligible_cleanup()
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "held-hash",
                DownloadCategory = "keep-seeding",
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                Status = QueueStatus.Failed,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public
                    }
                }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, ReasonCode = "client-failed", Strikes = 3 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 11, ReasonCode = "client-failed", Enabled = true, StrikeLimit = 3, IgnoredDownloads = "keep-seeding" }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var decisions = new HygieneQueueDecisionService(
                new HygieneQueueEvaluator(),
                states.Object,
                new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()),
                config.Object,
                new Mock<IHygieneActionRepository>().Object,
                new Mock<IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.Eligible.Should().BeFalse();
            assessment.WouldAct.Should().BeFalse();
            assessment.ActionExplanation.Should().Contain("ignore value");
        }

        [Test]
        public void completed_metadata_action_is_held_until_the_same_hash_is_grabbed_again()
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "repeated-hash",
                DownloadClientDownloadingMetadata = true,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                Status = QueueStatus.Downloading,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public
                    }
                }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, ReasonCode = "download-metadata", Strikes = 30 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 8, ReasonCode = "download-metadata", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 2 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var completedAt = DateTime.UtcNow.AddMinutes(-10);
            var actions = new Mock<IHygieneActionRepository>();
            actions.Setup(x => x.FindLatest(7, item.DownloadId, "download-metadata")).Returns(new HygieneAction
            {
                DownloadClientId = 7,
                DownloadId = item.DownloadId,
                ReasonCode = "download-metadata",
                Status = "completed",
                CreatedAt = completedAt
            });
            var history = new Mock<IDownloadHistoryService>();
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, actions.Object, history.Object);

            var held = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            held.WouldAct.Should().BeFalse();
            held.ActionExplanation.Should().Contain("already completed");

            history.Setup(x => x.GetLatestGrab(item.DownloadId)).Returns(new DownloadHistory
            {
                DownloadClientId = 9,
                DownloadId = item.DownloadId,
                EventType = DownloadHistoryEventType.DownloadGrabbed,
                Date = completedAt.AddMinutes(5)
            });

            decisions.Evaluate(new[] { item }).Should().ContainSingle().Which.WouldAct.Should().BeFalse();

            history.Setup(x => x.GetLatestGrab(item.DownloadId)).Returns(new DownloadHistory
            {
                DownloadClientId = 7,
                DownloadId = item.DownloadId,
                EventType = DownloadHistoryEventType.DownloadGrabbed,
                Date = completedAt.AddMinutes(5)
            });

            var repeated = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            repeated.WouldAct.Should().BeTrue();
            repeated.ActionExplanation.Should().Contain("grabbed again");
        }

        [TestCase(false, true, true, true, false)]
        [TestCase(true, false, true, true, false)]
        [TestCase(true, true, false, true, false)]
        [TestCase(true, true, true, false, false)]
        [TestCase(true, true, true, true, true)]
        public void warning_cleanup_requires_opt_in_gate_rule_and_public_torrent(bool optIn, bool gate, bool enabled, bool publicTorrent, bool wouldAct)
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "synthetic-warning",
                Status = QueueStatus.Warning,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = publicTorrent ? NzbDrone.Core.Indexers.IndexerPrivacy.Public : NzbDrone.Core.Indexers.IndexerPrivacy.Private
                    }
                }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, ReasonCode = "download-warning", Strikes = 3 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 9, ReasonCode = "download-warning", Enabled = enabled, WarningCleanupEnabled = optIn, DeleteFilesOnFailure = true, SearchForReplacement = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(gate);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.ReasonCode.Should().Be("download-warning");
            assessment.WouldAct.Should().Be(wouldAct);
            if (wouldAct)
            {
                assessment.ActionExplanation.Should().Contain("delete its source files").And.Contain("request a replacement search");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void warning_cleanup_for_non_torrents_requires_client_removability(bool canBeRemoved)
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "synthetic-usenet-warning",
                Status = QueueStatus.Warning,
                DownloadClientCanBeRemoved = canBeRemoved,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Usenet,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie { Movie = new NzbDrone.Core.Movies.Movie { Id = 107 } }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, ReasonCode = "download-warning", Strikes = 3 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 9, ReasonCode = "download-warning", Enabled = true, WarningCleanupEnabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            decisions.Evaluate(new[] { item }).Should().ContainSingle().Which.WouldAct.Should().Be(canBeRemoved);
        }

        [TestCase(true, true, true, true)]
        [TestCase(false, true, true, false)]
        [TestCase(true, false, true, false)]
        [TestCase(true, true, false, false)]
        public void metadata_rule_respects_gate_rule_and_torrent_privacy(bool enabled, bool gate, bool publicTorrent, bool wouldAct)
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "synthetic-metadata",
                Status = QueueStatus.Queued,
                DownloadClientDownloadingMetadata = true,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = publicTorrent ? NzbDrone.Core.Indexers.IndexerPrivacy.Public : NzbDrone.Core.Indexers.IndexerPrivacy.Private
                    }
                }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, ReasonCode = "download-metadata", Strikes = 3 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 9, ReasonCode = "download-metadata", Enabled = enabled, StrikeLimit = 3, StrikeIntervalMinutes = 5 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(gate);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.ReasonCode.Should().Be("download-metadata");
            assessment.WouldAct.Should().Be(wouldAct);

            item.DownloadClientDownloadingMetadata = false;
            decisions.Evaluate(new[] { item }).Should().ContainSingle().Which.WouldAct.Should().BeFalse();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void cumulative_rule_acts_after_twelve_alternating_slow_or_stalled_strikes(bool stalled)
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "alternating-test-hash",
                Status = QueueStatus.Downloading,
                SizeLeft = 1000,
                DownloadClientStalled = stalled,
                DownloadRateBytesPerSecond = 1024,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public
                    }
                }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState
                {
                    DownloadClientId = 7,
                    DownloadId = item.DownloadId,
                    ReasonCode = stalled ? "download-slow" : "download-stalled",
                    Strikes = 1,
                    UnstableRuleId = 8,
                    UnstableStrikes = 12
                }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 8, ReasonCode = "download-unstable", Enabled = true, StrikeLimit = 12, StrikeIntervalMinutes = 5, SearchForReplacement = false },
                new() { Id = 9, ReasonCode = stalled ? "download-stalled" : "download-slow", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5, MinimumDownloadRateKiBps = stalled ? 0 : 100 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;

            assessment.ReasonCode.Should().Be("download-unstable");
            assessment.RuleId.Should().Be(8);
            assessment.Strikes.Should().Be(12);
            assessment.UnstableStrikeLimit.Should().Be(12);
            assessment.Eligible.Should().BeTrue();
            assessment.WouldAct.Should().BeTrue();
            assessment.SearchForReplacement.Should().BeFalse();
        }

        [Test]
        public void cumulative_rule_cannot_bypass_an_ignored_slow_signal()
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "ignored-slow-hash",
                DownloadCategory = "keep",
                Status = QueueStatus.Downloading,
                SizeLeft = 1000,
                DownloadRateBytesPerSecond = 1024,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public
                    }
                }
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, UnstableRuleId = 8, UnstableStrikes = 12 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 8, ReasonCode = "download-unstable", Enabled = true, StrikeLimit = 12 },
                new() { Id = 9, ReasonCode = "download-slow", Enabled = true, StrikeLimit = 3, MinimumDownloadRateKiBps = 100, IgnoredDownloads = "keep" }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var decisions = new HygieneQueueDecisionService(
                new HygieneQueueEvaluator(),
                states.Object,
                new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()),
                config.Object,
                new Mock<IHygieneActionRepository>().Object,
                new Mock<IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.ReasonCode.Should().Be("download-slow");
            assessment.WouldAct.Should().BeFalse();
            assessment.ActionExplanation.Should().Contain("ignore value");
        }

        [Test]
        public void cumulative_limit_does_not_act_after_the_download_recovers()
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "recovered-test-hash",
                Status = QueueStatus.Downloading,
                SizeLeft = 1000,
                DownloadRateBytesPerSecond = 200 * 1024,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, UnstableRuleId = 8, UnstableStrikes = 12 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { Id = 8, ReasonCode = "download-unstable", Enabled = true, StrikeLimit = 12, StrikeIntervalMinutes = 5 },
                new() { Id = 9, ReasonCode = "download-slow", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5, MinimumDownloadRateKiBps = 100 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;

            assessment.ReasonCode.Should().Be("healthy");
            assessment.UnstableStrikes.Should().Be(12);
            assessment.UnstableStrikeLimit.Should().Be(12);
            assessment.Eligible.Should().BeFalse();
            assessment.WouldAct.Should().BeFalse();
        }

        [Test]
        public void reached_threshold_is_eligible_but_cannot_execute_cleanup()
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "test-hash",
                Status = QueueStatus.Failed
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState
                {
                    DownloadClientId = 7,
                    DownloadId = "test-hash",
                    ReasonCode = "client-failed",
                    Strikes = 3
                }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new() { ReasonCode = "client-failed", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(false);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;

            assessment.Strikes.Should().Be(3);
            assessment.Eligible.Should().BeTrue();
            assessment.WouldAct.Should().BeFalse();
        }

        [Test]
        public void pending_item_without_a_download_id_has_no_strikes()
        {
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new List<HygieneQueueState>());
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>());
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(false);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { new QueueItem { Status = QueueStatus.Delay } }).Should().ContainSingle().Subject;

            assessment.Strikes.Should().Be(0);
            assessment.Eligible.Should().BeFalse();
            assessment.WouldAct.Should().BeFalse();
        }

        [Test]
        public void private_torrent_release_is_held_even_when_gate_and_rule_are_enabled()
        {
            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "private-test-hash",
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                Status = QueueStatus.Failed,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Private
                    }
                }
            };
            var existingState = new HygieneQueueState { DownloadClientId = 7, DownloadId = "private-test-hash", ReasonCode = "client-failed", Strikes = 3 };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[] { existingState });
            var rule = new HygieneRule { Id = 8, ReasonCode = "client-failed", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 };
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule> { rule });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;

            assessment.Eligible.Should().BeTrue();
            assessment.WouldAct.Should().BeFalse();
            assessment.ActionExplanation.Should().Contain("private");

            rule.PrivateTorrentAction = "category";
            item.DownloadClientHasPostImportCategory = true;
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeTrue();
            assessment.ActionMode.Should().Be("category");

            rule.PrivateTorrentAction = "remove";
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeTrue();
            assessment.ActionMode.Should().Be("remove");

            existingState.ConsecutiveRuleId = 99;
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.Strikes.Should().Be(0);
            assessment.WouldAct.Should().BeFalse();
            existingState.ConsecutiveRuleId = rule.Id;

            rule.TorrentPrivacyScope = "public";
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeFalse();
            assessment.RuleId.Should().BeNull();

            rule.TorrentPrivacyScope = "private";
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeTrue();

            item.RemoteRelease.Release.IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.SemiPrivate;
            decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject.WouldAct.Should().BeTrue();
            item.RemoteRelease.Release.IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public;
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.RuleId.Should().BeNull();
            assessment.WouldAct.Should().BeFalse();
            rule.TorrentPrivacyScope = "all";

            item.Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Usenet;
            rule.ChangeCategoryInsteadOfRemoval = true;
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeTrue();
            assessment.ActionMode.Should().Be("category");

            item.HygieneImportRescueStatus = "requested";
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeFalse();
            assessment.ActionExplanation.Should().Contain("Force-import rescue");
            item.HygieneImportRescueStatus = null;

            item.Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent;
            item.RemoteRelease.Release = null;
            assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;
            assessment.WouldAct.Should().BeFalse();
        }

        [TestCase("download-stalled", true, true, true, false, true)]
        [TestCase("download-slow", false, true, true, false, true)]
        [TestCase("download-stalled", true, true, true, true, true)]
        [TestCase("download-stalled", true, true, true, false, false)]
        [TestCase("download-stalled", true, false, true, false, true)]
        [TestCase("download-slow", false, false, true, false, true)]
        [TestCase("download-stalled", true, true, false, false, true)]
        [TestCase("download-slow", false, true, false, false, true)]
        public void stalled_and_slow_downloads_act_only_with_an_eligible_rule_and_open_gate(string reasonCode, bool stalled, bool gateEnabled, bool torrent, bool deleteFilesOnFailure, bool searchForReplacement)
        {
            NzbDrone.Core.Modules.RemoteRelease remoteRelease = null;

            if (torrent)
            {
                remoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public
                    }
                };
            }

            var item = new QueueItem
            {
                DownloadClientId = 7,
                DownloadId = "monitor-only-test-hash",
                Status = QueueStatus.Downloading,
                SizeLeft = 1000,
                DownloadClientStalled = stalled,
                DownloadRateBytesPerSecond = 1024,
                Protocol = torrent ? NzbDrone.Core.Indexers.DownloadProtocol.Torrent : NzbDrone.Core.Indexers.DownloadProtocol.Usenet,
                RemoteRelease = remoteRelease
            };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>())).Returns(new[]
            {
                new HygieneQueueState { DownloadClientId = 7, DownloadId = item.DownloadId, ReasonCode = reasonCode, Strikes = 3 }
            });
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(new List<HygieneRule>
            {
                new()
                {
                    Id = 9,
                    ReasonCode = reasonCode,
                    Enabled = true,
                    DeleteFilesOnFailure = deleteFilesOnFailure,
                    SearchForReplacement = searchForReplacement,
                    StrikeLimit = 3,
                    StrikeIntervalMinutes = 5,
                    MinimumDownloadRateKiBps = stalled ? 0 : 100
                }
            });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(gateEnabled);
            var decisions = new HygieneQueueDecisionService(new HygieneQueueEvaluator(), states.Object, new HygieneRuleService(rules.Object, NLog.LogManager.GetCurrentClassLogger()), config.Object, new Mock<IHygieneActionRepository>().Object, new Mock<NzbDrone.Core.Download.History.IDownloadHistoryService>().Object);

            var assessment = decisions.Evaluate(new[] { item }).Should().ContainSingle().Subject;

            assessment.ReasonCode.Should().Be(reasonCode);
            assessment.RuleId.Should().Be(9);
            assessment.Eligible.Should().BeTrue();
            assessment.DeleteFilesOnFailure.Should().Be(deleteFilesOnFailure);
            assessment.SearchForReplacement.Should().Be(searchForReplacement && torrent);
            assessment.WouldAct.Should().Be(gateEnabled && torrent);
            assessment.ActionExplanation.Should().Contain(
                !torrent ? "only for torrent downloads" :
                gateEnabled ? deleteFilesOnFailure ? "delete its source files" : "keep its source files" : "global Hygiene gate");
            if (gateEnabled && torrent)
            {
                assessment.ActionExplanation.Should().Contain(searchForReplacement ? "request a replacement search" : "skip the replacement search");
            }
        }
    }
}
