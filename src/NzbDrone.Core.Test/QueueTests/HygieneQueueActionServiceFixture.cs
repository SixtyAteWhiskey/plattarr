using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Blocklisting;
using NzbDrone.Core.Tv.Downloads;
using NzbDrone.Core.Tv.History;
using NzbDrone.Core.Tv.Search;
using NzbDrone.Test.Common;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneQueueActionServiceFixture : CoreTest
    {
        [Test]
        public void queue_actions_wait_for_their_schedule()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.Service.ProcessScheduled(new[] { context.QueueItem }, false, true);
            context.Actions.Should().BeEmpty();

            context.Service.ProcessScheduled(new[] { context.QueueItem }, true, false);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
        }

        [Test]
        public void content_actions_wait_for_their_own_schedule()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.UseContentAction(true);
            context.Service.ProcessScheduled(new[] { context.QueueItem }, true, false);
            context.Actions.Should().BeEmpty();

            context.Service.ProcessScheduled(new[] { context.QueueItem }, false, true);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
        }

        [Test]
        public void interrupted_action_finishes_without_waiting_for_the_next_custom_schedule()
        {
            var context = new ActionContext(MediaKind.Movies, true, "download-metadata");
            context.TrackedDownload.DownloadItem.DownloadClientNetworkUnavailable = true;
            context.Service.ProcessScheduled(new[] { context.QueueItem }, true, false);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("paused");

            context.TrackedDownload.DownloadItem.DownloadClientNetworkUnavailable = false;
            context.Service.ProcessScheduled(new[] { context.QueueItem }, false, false);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
        }

        [TestCase(MediaKind.Movies)]
        [TestCase(MediaKind.Tv)]
        [TestCase(MediaKind.Music)]
        public void connection_lost_after_preview_pauses_removal_and_resumes_after_recovery(MediaKind kind)
        {
            var context = new ActionContext(kind, true, "download-metadata");
            context.TrackedDownload.DownloadItem.DownloadClientNetworkUnavailable = true;

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("paused");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);

            context.TrackedDownload.DownloadItem.DownloadClientNetworkUnavailable = false;
            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
        }

        [Test]
        public void repeated_movie_failures_stop_automatic_replacement_but_record_the_failure()
        {
            var context = new ActionContext(MediaKind.Movies, true, "download-slow");
            var movie = new NzbDrone.Core.Movies.Movie { Id = 107 };
            ((NzbDrone.Core.Movies.Parser.Model.RemoteMovie)context.TrackedDownload.RemoteRelease).Movie = movie;
            context.DownloadHistory.Setup(x => x.CountRecentFailedDownloads(MediaKind.Movies, movie.Id, It.IsAny<DateTime>()))
                .Returns(2);

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.Actions[0].Checkpoint.Should().Be("replacement-skipped");
            context.Actions[0].SearchForReplacement.Should().BeFalse();
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, true), Times.Once);
        }

        [Test]
        public void mixed_content_skips_only_blocked_files_and_completes_a_journal_entry()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.UseContentAction(false);
            context.DownloadClient.As<IHygieneFileClient>()
                .Setup(x => x.SkipHygieneFiles("test-download", It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<IReadOnlyCollection<string>>()))
                .Returns("observed-skipped");

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.Actions[0].ContentActionMode.Should().Be("skip");
            context.Actions[0].Checkpoint.Should().Be("files-skipped");
            context.Actions[0].Status.Should().Be("completed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void blocked_content_removal_uses_failed_download_handoff()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.UseContentAction(true);

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.Actions[0].ContentActionMode.Should().Be("remove");
            context.Actions[0].Status.Should().Be("completed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
        }

        [Test]
        public void content_action_pauses_when_opt_in_is_disabled_before_execution()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.UseContentAction(false);
            context.ContentEnabled = false;

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().BeEmpty();
            context.DownloadClient.As<IHygieneFileClient>()
                .Verify(x => x.SkipHygieneFiles(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<IReadOnlyCollection<string>>()), Times.Never);
        }

        [Test]
        public void private_torrent_category_action_keeps_client_job_without_blocklisting()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.QueueItem.Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent;
            context.QueueItem.DownloadClientHasPostImportCategory = true;
            context.QueueItem.RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
            {
                Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                {
                    IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Private
                }
            };
            context.TrackedDownload.Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent;
            context.TrackedDownload.RemoteRelease = context.QueueItem.RemoteRelease;
            context.Assessment.ActionMode = "category";
            context.DownloadClient.As<IHygieneCategoryClient>()
                .Setup(x => x.ChangeToPostImportCategory("test-download", MediaKind.Movies))
                .Returns("observed-category");

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.Actions[0].Status.Should().Be("completed");
            context.Actions[0].Checkpoint.Should().Be("category-changed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
        }

        [TestCase(MediaKind.Movies)]
        [TestCase(MediaKind.Tv)]
        [TestCase(MediaKind.Music)]
        public void keep_private_action_blocklists_and_replaces_without_mutating_client_job_or_files(MediaKind kind)
        {
            var context = new ActionContext(kind, true, "download-stalled");
            context.QueueItem.RemoteRelease.Release.IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Private;
            context.Assessment.ActionMode = "keep";
            context.FailedDownloads.Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Returns(new DownloadFailedEvent { Kind = kind, ItemIds = new List<int> { 107 } });

            context.Service.Process(new[] { context.QueueItem });
            context.Service.Process(new[] { context.QueueItem });

            var action = context.Actions.Should().ContainSingle().Subject;
            action.Status.Should().Be("completed");
            action.ClientRemovalStatus.Should().Be("kept-in-client");
            action.DeleteFilesOnFailure.Should().BeFalse();
            action.SourceDeletionStatus.Should().Be("not-requested");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.DownloadClient.As<IHygieneCategoryClient>().Verify(x => x.ChangeToPostImportCategory(It.IsAny<string>(), It.IsAny<MediaKind>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
        }

        [Test]
        public void client_category_change_to_ignored_value_pauses_prepared_removal()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-stalled");
            context.Assessment.IgnoredDownloads = "keep";
            context.TrackedDownload.DownloadItem.Category = "keep";

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("paused");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void completed_metadata_action_does_not_repeat_without_a_new_grab()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-metadata");
            var completedAt = DateTime.UtcNow.AddMinutes(-10);
            context.Actions.Add(new HygieneAction
            {
                Id = 1,
                DownloadClientId = context.QueueItem.DownloadClientId,
                DownloadId = context.QueueItem.DownloadId,
                ReasonCode = "download-metadata",
                Status = "completed",
                CreatedAt = completedAt
            });
            context.DownloadHistory.Setup(x => x.GetLatestGrab(context.QueueItem.DownloadId))
                .Returns(new DownloadHistory
                {
                    DownloadClientId = context.QueueItem.DownloadClientId,
                    DownloadId = context.QueueItem.DownloadId,
                    EventType = DownloadHistoryEventType.DownloadGrabbed,
                    Date = completedAt.AddMinutes(-5)
                });

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void qbit_removal_evidence_is_recorded_separately_from_source_deletion()
        {
            var context = new ActionContext(
                MediaKind.Tv,
                true,
                "download-stalled",
                deleteFilesOnFailure: true,
                removalEvidence: new DownloadRemovalEvidence
                {
                    ClientStatus = "observed-absent",
                    SourceStatus = "observed-present"
                });

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.Actions[0].Status.Should().Be("completed");
            context.Actions[0].ClientRemovalStatus.Should().Be("observed-absent");
            context.Actions[0].SourceDeletionStatus.Should().Be("observed-present");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void qbit_job_still_listed_keeps_hygiene_at_client_removal()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-stalled", removalEvidence: new DownloadRemovalEvidence
            {
                ClientStatus = "still-listed",
                SourceStatus = "unverified"
            });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);

            context.Actions.Should().ContainSingle();
            context.Actions[0].Status.Should().Be("failed");
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].ClientRemovalStatus.Should().Be("still-listed");
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void new_grab_of_completed_metadata_hash_is_removed_once_without_another_search()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-metadata");
            var completedAt = DateTime.UtcNow.AddMinutes(-10);
            context.Actions.Add(new HygieneAction
            {
                Id = 1,
                DownloadClientId = context.QueueItem.DownloadClientId,
                DownloadId = context.QueueItem.DownloadId,
                ReasonCode = "download-metadata",
                Status = "completed",
                CreatedAt = completedAt
            });
            context.DownloadHistory.Setup(x => x.GetLatestGrab(context.QueueItem.DownloadId))
                .Returns(new DownloadHistory
                {
                    DownloadClientId = context.QueueItem.DownloadClientId,
                    DownloadId = context.QueueItem.DownloadId,
                    EventType = DownloadHistoryEventType.DownloadGrabbed,
                    Date = completedAt.AddMinutes(5)
                });

            context.Service.Process(new[] { context.QueueItem });
            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().HaveCount(2);
            context.Actions[1].Status.Should().Be("completed");
            context.Actions[1].SearchForReplacement.Should().BeFalse();
            context.Actions[1].RecoveryPath.Should().Contain("same torrent hash");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, true), Times.Once);
        }

        [Test]
        public void preview_candidates_match_new_actions_for_the_same_queue_snapshot()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.QueueItem.RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie { Movie = new NzbDrone.Core.Movies.Movie { Id = 107 } };
            var belowLimit = new QueueItem
            {
                Id = 13,
                DownloadClientId = 4,
                DownloadId = "below-limit",
                Status = QueueStatus.Failed,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie { Movie = new NzbDrone.Core.Movies.Movie { Id = 107 } }
            };
            var privateTorrent = new QueueItem
            {
                Id = 14,
                DownloadClientId = 4,
                DownloadId = "private-torrent",
                Status = QueueStatus.Failed,
                Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Private
                    }
                }
            };
            var queue = new[] { context.QueueItem, belowLimit, privateTorrent };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>()))
                .Returns((IEnumerable<(int, string)> identities) => new[]
                {
                    new HygieneQueueState { DownloadClientId = 4, DownloadId = "test-download", ReasonCode = "client-failed", Strikes = 3 },
                    new HygieneQueueState { DownloadClientId = 4, DownloadId = "below-limit", ReasonCode = "client-failed", Strikes = 2 },
                    new HygieneQueueState { DownloadClientId = 4, DownloadId = "private-torrent", ReasonCode = "client-failed", Strikes = 3 }
                }.Where(state => identities.Contains((state.DownloadClientId, state.DownloadId))).ToList());
            var rule = new HygieneRule { Id = 9, ReasonCode = "client-failed", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 };
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(() => new List<HygieneRule> { rule });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(() => context.GateEnabled);
            var decisions = new HygieneQueueDecisionService(
                new HygieneQueueEvaluator(),
                states.Object,
                new HygieneRuleService(rules.Object, TestLogger),
                config.Object,
                new Mock<IHygieneActionRepository>().Object,
                new Mock<IDownloadHistoryService>().Object);
            context.Decisions.Setup(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()))
                .Returns((IEnumerable<QueueItem> items) => decisions.Evaluate(items));

            var preview = decisions.Evaluate(queue);

            preview.Where(x => x.WouldAct).Select(x => x.QueueId).Should().Equal(context.QueueItem.Id);
            preview.Single(x => x.QueueId == belowLimit.Id).Eligible.Should().BeFalse();
            preview.Single(x => x.QueueId == privateTorrent.Id).Eligible.Should().BeTrue();
            preview.Single(x => x.QueueId == privateTorrent.Id).WouldAct.Should().BeFalse();

            context.Service.Process(queue);

            context.Actions.Should().ContainSingle().Which.DownloadId.Should().Be(context.QueueItem.DownloadId);
            context.Actions[0].Status.Should().Be("completed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
        }

        [Test]
        public void rule_disabled_after_preview_prevents_a_new_action()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.QueueItem.RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie { Movie = new NzbDrone.Core.Movies.Movie { Id = 107 } };
            var states = new Mock<IHygieneQueueStateRepository>();
            states.Setup(x => x.FindByIdentities(It.IsAny<IEnumerable<(int, string)>>()))
                .Returns(new[] { new HygieneQueueState { DownloadClientId = 4, DownloadId = "test-download", ReasonCode = "client-failed", Strikes = 3 } });
            var rule = new HygieneRule { Id = 9, ReasonCode = "client-failed", Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5 };
            var rules = new Mock<IHygieneRuleRepository>();
            rules.Setup(x => x.All()).Returns(() => new List<HygieneRule> { rule });
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.HygieneActionsEnabled).Returns(() => context.GateEnabled);
            var decisions = new HygieneQueueDecisionService(
                new HygieneQueueEvaluator(),
                states.Object,
                new HygieneRuleService(rules.Object, TestLogger),
                config.Object,
                new Mock<IHygieneActionRepository>().Object,
                new Mock<IDownloadHistoryService>().Object);
            context.Decisions.Setup(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()))
                .Returns((IEnumerable<QueueItem> items) => decisions.Evaluate(items));

            decisions.Evaluate(new[] { context.QueueItem }).Should().ContainSingle().Which.WouldAct.Should().BeTrue();
            rule.Enabled = false;

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().BeEmpty();
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
        }

        [TestCase(MediaKind.Movies)]
        [TestCase(MediaKind.Tv)]
        [TestCase(MediaKind.Music)]
        public void eligible_media_kind_is_removed_without_deleting_source_data_and_journaled(MediaKind kind)
        {
            var context = new ActionContext(kind, true);

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
            context.Actions[0].Checkpoint.Should().Be("replacement-requested");
            context.Actions[0].RuleId.Should().Be(9);
            context.Actions[0].DeleteFilesOnFailure.Should().BeFalse();
        }

        [TestCase(MediaKind.Movies)]
        [TestCase(MediaKind.Tv)]
        [TestCase(MediaKind.Music)]
        public void opted_in_rule_removes_client_job_and_source_files(MediaKind kind)
        {
            var context = new ActionContext(kind, true, "download-stalled", deleteFilesOnFailure: true);

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), true), Times.Once);
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Never);
            context.Actions.Should().ContainSingle().Which.DeleteFilesOnFailure.Should().BeTrue();
            context.Actions[0].Status.Should().Be("completed");
        }

        [TestCase("download-stalled")]
        [TestCase("download-slow")]
        [TestCase("download-unstable")]
        [TestCase("download-metadata")]
        [TestCase("download-warning")]
        public void eligible_stalled_or_slow_torrent_is_removed_without_deleting_files(string reasonCode)
        {
            var context = new ActionContext(MediaKind.Movies, true, reasonCode);

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
            context.Actions[0].ReasonCode.Should().Be(reasonCode);
            context.Actions[0].Checkpoint.Should().Be("replacement-requested");
        }

        [Test]
        public void warning_rule_can_delete_source_and_request_replacement()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-warning", deleteFilesOnFailure: true, searchForReplacement: true);

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), true), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
        }

        [Test]
        public void warning_cleanup_pauses_if_client_job_has_disappeared()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-warning", deleteFilesOnFailure: true);
            context.DownloadClient.Setup(x => x.GetItems()).Returns(new List<DownloadClientItem>());

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void metadata_cleanup_pauses_if_metadata_finished_before_client_removal()
        {
            var context = new ActionContext(MediaKind.Movies, true, "download-metadata");
            context.TrackedDownload.DownloadItem.DownloadClientDownloadingMetadata = false;

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void stalled_tv_torrent_is_marked_failed_without_suppressing_redownload()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-stalled");
            TrackedDownload failedDownload = null;
            bool? skipRedownload = null;
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()))
                .Callback<TrackedDownload, bool>((download, skip) =>
                {
                    failedDownload = download;
                    skipRedownload = skip;
                });

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            failedDownload.Should().BeSameAs(context.TrackedDownload);
            failedDownload.Kind.Should().Be(MediaKind.Tv);
            skipRedownload.Should().BeFalse();
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
            context.Actions[0].Checkpoint.Should().Be("replacement-requested");
        }

        [TestCase(MediaKind.Movies)]
        [TestCase(MediaKind.Tv)]
        [TestCase(MediaKind.Music)]
        public void rule_can_block_replacement_search_without_skipping_failure_recording(MediaKind kind)
        {
            var context = new ActionContext(kind, true, "download-stalled", searchForReplacement: false);

            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, true), Times.Once);
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
            context.Actions.Should().ContainSingle();
            context.Actions[0].Status.Should().Be("completed");
            context.Actions[0].Checkpoint.Should().Be("replacement-skipped");
            context.Actions[0].SearchForReplacement.Should().BeFalse();
            context.Actions[0].ReplacementSearchStatus.Should().Be("skipped");
            context.Actions[0].ReplacementSearchCommandId.Should().BeNull();
        }

        [Test]
        public void linked_search_completion_records_zero_grabs_separately_from_action_completion()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Returns(new DownloadFailedEvent
                {
                    Kind = MediaKind.Tv,
                    ItemIds = new List<int> { 7, 1, 2 },
                    ReplacementSearchCommandId = 83
                });
            var command = new CommandModel
            {
                Id = 83,
                Status = CommandStatus.Completed,
                EndedAt = DateTime.UtcNow,
                Body = new EpisodeSearchCommand(new List<int> { 1, 2, 7 }) { GrabbedCount = 0 }
            };
            context.CommandQueue.Setup(x => x.Get(83)).Returns(command);

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle();
            context.Actions[0].Status.Should().Be("completed");
            context.Actions[0].ReplacementTargetIds.Should().Be("1,2,7");
            context.Actions[0].ReplacementSearchCommandId.Should().Be(83);
            context.Actions[0].ReplacementSearchStatus.Should().Be("completed");
            context.Actions[0].ReplacementGrabCount.Should().Be(0);
        }

        [Test]
        public void later_search_completion_records_grab_count_without_changing_cleanup_status()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Returns(new DownloadFailedEvent
                {
                    Kind = MediaKind.Tv,
                    ItemIds = new List<int> { 1, 2, 3, 4, 5, 6, 7 },
                    ReplacementSearchCommandId = 83
                });
            context.CommandQueue.Setup(x => x.Get(83)).Returns(new CommandModel
            {
                Id = 83,
                Status = CommandStatus.Queued,
                Body = new EpisodeSearchCommand(new List<int> { 1, 2, 3, 4, 5, 6, 7 })
            });
            context.Service.Process(new[] { context.QueueItem });

            var completed = new CommandModel
            {
                Id = 83,
                Status = CommandStatus.Completed,
                EndedAt = DateTime.UtcNow,
                Body = new EpisodeSearchCommand(new List<int> { 1, 2, 3, 4, 5, 6, 7 }) { GrabbedCount = 1 }
            };
            ((HygieneQueueActionService)context.Service).Handle(new CommandExecutedEvent(completed));

            context.Actions[0].Status.Should().Be("completed");
            context.Actions[0].ReplacementSearchStatus.Should().Be("completed");
            context.Actions[0].ReplacementGrabCount.Should().Be(1);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void stalled_tv_torrent_records_failure_and_applies_rule_search_choice(bool searchForReplacement)
        {
            var grabbedHistory = new EpisodeHistory
            {
                Id = 3,
                MediaKind = MediaKind.Tv,
                EventType = EpisodeHistoryEventType.Grabbed,
                ParentId = 42,
                ItemId = 314,
                DownloadId = "test-download",
                SourceTitle = "Synthetic.Show.S01E01.720p-GROUP",
                Quality = new NzbDrone.Core.Qualities.QualityModel(NzbDrone.Core.Qualities.Quality.HDTV720p),
                Languages = new List<NzbDrone.Core.Languages.Language>(),
                Date = DateTime.UtcNow
            };
            grabbedHistory.Data[EpisodeHistory.RELEASE_SOURCE] = NzbDrone.Core.Parser.Model.ReleaseSourceType.Rss.ToString();
            grabbedHistory.Data["publishedDate"] = "2026-10-01T12:00:00Z";
            grabbedHistory.Data["protocol"] = ((int)NzbDrone.Core.Indexers.DownloadProtocol.Torrent).ToString();
            grabbedHistory.Data["size"] = "1073741824";
            grabbedHistory.Data[EpisodeHistory.INDEXER] = "synthetic-indexer";

            var history = new List<EpisodeHistory>();
            var historyRepository = new Mock<IHistoryRepository>();
            historyRepository.Setup(x => x.Insert(It.IsAny<EpisodeHistory>()))
                .Callback<EpisodeHistory>(history.Add)
                .Returns<EpisodeHistory>(item => item);
            var historyService = new NzbDrone.Core.Tv.History.HistoryService(historyRepository.Object, TestLogger);

            var blocklist = new List<NzbDrone.Core.Tv.Blocklisting.Blocklist>();
            var blocklistRepository = new Mock<IBlocklistRepository>();
            blocklistRepository.Setup(x => x.Insert(It.IsAny<NzbDrone.Core.Tv.Blocklisting.Blocklist>()))
                .Callback<NzbDrone.Core.Tv.Blocklisting.Blocklist>(blocklist.Add)
                .Returns<NzbDrone.Core.Tv.Blocklisting.Blocklist>(item => item);
            var blocklistService = new NzbDrone.Core.Tv.Blocklisting.BlocklistService(blocklistRepository.Object);

            EpisodeSearchCommand replacementSearch = null;
            var commandQueue = new Mock<IManageCommandQueue>();
            commandQueue.Setup(x => x.Push(It.IsAny<EpisodeSearchCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                .Callback<EpisodeSearchCommand, CommandPriority, CommandTrigger>((command, _, _) => replacementSearch = command)
                .Returns((CommandModel)null);
            var searcher = new TvRedownloadSearcher(new Mock<IEpisodeService>().Object, commandQueue.Object, TestLogger);
            var config = new Mock<IConfigService>();
            config.SetupGet(x => x.AutoRedownloadFailed).Returns(true);
            config.SetupGet(x => x.AutoRedownloadFailedFromInteractiveSearch).Returns(true);
            var redownload = new RedownloadFailedDownloadService(config.Object, new[] { (IRedownloadSearcher)searcher }, TestLogger);

            var historyReader = new Mock<IHistoryService>();
            historyReader.Setup(x => x.Find("test-download", EpisodeHistoryEventType.Grabbed))
                .Returns(new List<EpisodeHistory> { grabbedHistory });
            var tvSource = new TvFailedDownloadSource(historyReader.Object);
            var eventAggregator = new Mock<IEventAggregator>();
            eventAggregator.Setup(x => x.PublishEvent(It.IsAny<DownloadFailedEvent>()))
                .Callback<DownloadFailedEvent>(failure =>
                {
                    historyService.Handle(failure);
                    blocklistService.Handle(failure);
                    redownload.Handle(failure);
                });
            var failedDownloadService = new FailedDownloadService(new[] { (IFailedDownloadSource)tvSource }, eventAggregator.Object);

            var context = new ActionContext(MediaKind.Tv, true, "download-stalled", failedDownloadService, searchForReplacement: searchForReplacement);
            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            history.Should().ContainSingle().Which.EventType.Should().Be(EpisodeHistoryEventType.DownloadFailed);
            history[0].ParentId.Should().Be(42);
            history[0].ItemId.Should().Be(314);
            history[0].DownloadId.Should().Be("test-download");
            blocklist.Should().ContainSingle().Which.TorrentInfoHash.Should().Be("test-download");
            blocklist[0].ParentId.Should().Be(42);
            if (searchForReplacement)
            {
                replacementSearch.Should().NotBeNull();
                replacementSearch.EpisodeIds.Should().Equal(314);
            }
            else
            {
                replacementSearch.Should().BeNull();
            }

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("completed");
            context.Actions[0].Checkpoint.Should().Be(searchForReplacement ? "replacement-requested" : "replacement-skipped");
        }

        [Test]
        public void global_gate_prevents_all_executor_work()
        {
            var context = new ActionContext(MediaKind.Movies, false, deleteFilesOnFailure: true);

            context.Service.Process(new[] { context.QueueItem });

            context.Decisions.Verify(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()), Times.Never);
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.Actions.Should().BeEmpty();
        }

        [Test]
        public void failed_client_removal_stays_journaled_and_retries_at_the_last_checkpoint()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            var failFirstAttempt = true;
            context.DownloadClient
                .Setup(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated client outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("failed");
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].LastError.Should().Be("InvalidOperationException (client-removal)");
            context.Actions[0].RetryCount.Should().Be(1);
            context.Actions[0].NextAttemptAt.Should().BeAfter(DateTime.UtcNow);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);

            context.Service.Process(new[] { context.QueueItem });
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);

            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Exactly(2));
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
            context.Actions[0].Status.Should().Be("completed");
        }

        [Test]
        public void disabling_file_deletion_before_a_prepared_retry_keeps_source_files()
        {
            var context = new ActionContext(MediaKind.Tv, true, deleteFilesOnFailure: true);
            var failFirstAttempt = true;
            context.DownloadClient
                .Setup(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), true))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated client outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].DeleteFilesOnFailure.Should().BeTrue();

            context.Assessment.DeleteFilesOnFailure = false;
            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), true), Times.Once);
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.Actions[0].DeleteFilesOnFailure.Should().BeFalse();
            context.Actions[0].Status.Should().Be("completed");
        }

        [Test]
        public void disabling_search_before_a_prepared_retry_suppresses_replacement()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-stalled");
            var failFirstAttempt = true;
            context.DownloadClient
                .Setup(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated client outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].SearchForReplacement.Should().BeTrue();

            context.Assessment.SearchForReplacement = false;
            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(new[] { context.QueueItem });

            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, true), Times.Once);
            context.Actions[0].SearchForReplacement.Should().BeFalse();
            context.Actions[0].Checkpoint.Should().Be("replacement-skipped");
            context.Actions[0].Status.Should().Be("completed");
        }

        [Test]
        public void enabling_search_does_not_escalate_an_existing_prepared_action()
        {
            var context = new ActionContext(MediaKind.Tv, true, "download-stalled", searchForReplacement: false);
            var failFirstAttempt = true;
            context.DownloadClient
                .Setup(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated client outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].SearchForReplacement.Should().BeFalse();

            context.Assessment.SearchForReplacement = true;
            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(new[] { context.QueueItem });

            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, true), Times.Once);
            context.Actions[0].SearchForReplacement.Should().BeFalse();
            context.Actions[0].Checkpoint.Should().Be("replacement-skipped");
        }

        [Test]
        public void enabling_file_deletion_does_not_escalate_an_existing_prepared_action()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            var failFirstAttempt = true;
            context.DownloadClient
                .Setup(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated client outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].DeleteFilesOnFailure.Should().BeFalse();

            context.Assessment.DeleteFilesOnFailure = true;
            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(new[] { context.QueueItem });

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Exactly(2));
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), true), Times.Never);
            context.Actions[0].DeleteFilesOnFailure.Should().BeFalse();
            context.Actions[0].Status.Should().Be("completed");
        }

        [Test]
        public void failed_client_listing_records_safe_failure_stage_without_exception_details()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.DownloadClient
                .Setup(x => x.GetItems())
                .Throws(new DownloadClientException("private path /not-for-logs"));

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("failed");
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].LastError.Should().Be("DownloadClientException (client-list)");
            context.Actions[0].LastError.Should().NotContain("private path");
        }

        [Test]
        public void failed_client_removal_records_safe_failure_stage_without_exception_details()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.DownloadClient
                .Setup(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false))
                .Throws(new DownloadClientException("private path /not-for-logs"));

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("failed");
            context.Actions[0].Checkpoint.Should().Be("prepared");
            context.Actions[0].LastError.Should().Be("DownloadClientException (client-removal)");
            context.Actions[0].LastError.Should().NotContain("private path");
        }

        [Test]
        public void repeated_failures_use_exponential_retry_backoff_capped_at_one_hour()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.DownloadClient
                .Setup(x => x.GetItems())
                .Throws(new DownloadClientException("client unavailable"));

            for (var attempt = 0; attempt < 7; attempt++)
            {
                context.Service.Process(new[] { context.QueueItem });
                context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            }

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(8);

            context.Actions[0].RetryCount.Should().Be(8);
            context.Actions[0].NextAttemptAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(59));
            context.Actions[0].NextAttemptAt.Should().BeBefore(DateTime.UtcNow.AddMinutes(61));
        }

        [Test]
        public void later_queue_refresh_resumes_after_client_removal_without_removing_the_job_twice()
        {
            var context = new ActionContext(MediaKind.Music, true);
            var failFirstAttempt = true;
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated event outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("failed");
            context.Actions[0].Checkpoint.Should().Be("client-removed");

            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(Array.Empty<QueueItem>());

            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Exactly(2));
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
            context.Actions[0].Status.Should().Be("completed");
        }

        [Test]
        public void interrupted_action_resumes_even_if_it_is_not_in_the_current_queue()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            var failFirstAttempt = true;
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Callback(() =>
                {
                    if (failFirstAttempt)
                    {
                        failFirstAttempt = false;
                        throw new InvalidOperationException("simulated event outage");
                    }
                });

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);
            context.Actions[0].Checkpoint.Should().Be("client-removed");

            context.Actions[0].NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            context.Service.Process(Array.Empty<QueueItem>());

            context.Actions[0].Status.Should().Be("completed");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Exactly(2));
        }

        [Test]
        public void gate_closing_mid_action_pauses_at_the_next_checkpoint_and_can_resume()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Callback(() => context.GateEnabled = false);

            context.Service.Process(new[] { context.QueueItem });

            context.Actions.Should().ContainSingle().Which.Status.Should().Be("paused");
            context.Actions[0].Checkpoint.Should().Be("failure-recorded");
            context.TrackedDownloads.Verify(x => x.StopTracking(It.IsAny<string>()), Times.Never);

            context.GateEnabled = true;
            context.Service.Process(Array.Empty<QueueItem>());

            context.Actions[0].Status.Should().Be("completed");
            context.TrackedDownloads.Verify(x => x.StopTracking("test-download"), Times.Once);
        }

        [Test]
        public void gate_off_pauses_an_interrupted_action_on_the_next_queue_refresh()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            context.FailedDownloads
                .Setup(x => x.MarkAsFailed(context.TrackedDownload, false))
                .Throws(new InvalidOperationException("simulated event outage"));

            context.Service.Process(new[] { context.QueueItem });
            ExceptionVerification.ExpectedWarns(1);
            context.Actions[0].Checkpoint.Should().Be("client-removed");

            context.GateEnabled = false;
            context.Service.Process(Array.Empty<QueueItem>());

            context.Actions[0].Status.Should().Be("paused");
            context.Actions[0].Checkpoint.Should().Be("client-removed");
            context.FailedDownloads.Verify(x => x.MarkAsFailed(context.TrackedDownload, false), Times.Once);
        }

        [Test]
        public void journal_resume_does_not_continue_against_a_different_download_client()
        {
            var context = new ActionContext(MediaKind.Tv, true);
            var action = new HygieneAction
            {
                Id = 15,
                DownloadClientId = context.QueueItem.DownloadClientId,
                DownloadId = context.QueueItem.DownloadId,
                MediaKind = (int)MediaKind.Tv,
                ReasonCode = "client-failed",
                RuleId = 9,
                Status = "failed",
                Checkpoint = "client-removed",
                RecoveryPath = "manual recovery"
            };
            context.Actions.Add(action);
            var otherClientDownload = new TrackedDownload
            {
                DownloadClient = context.QueueItem.DownloadClientId + 1,
                DownloadItem = new DownloadClientItem { DownloadId = context.QueueItem.DownloadId, CanBeRemoved = true },
                Kind = MediaKind.Tv,
                State = TrackedDownloadState.Downloading
            };
            context.TrackedDownloads.Setup(x => x.Find(context.QueueItem.DownloadId)).Returns(otherClientDownload);

            context.Service.Process(Array.Empty<QueueItem>());
            ExceptionVerification.ExpectedWarns(1);

            action.Status.Should().Be("failed");
            action.Checkpoint.Should().Be("client-removed");
            action.LastError.Should().Be(nameof(InvalidOperationException));
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
            context.TrackedDownloads.Verify(x => x.StopTracking(It.IsAny<string>()), Times.Never);
        }

        [Test]
        public void action_is_completed_if_tracking_stopped_before_the_final_journal_write()
        {
            var context = new ActionContext(MediaKind.Music, true);
            var action = new HygieneAction
            {
                Id = 11,
                DownloadClientId = context.QueueItem.DownloadClientId,
                DownloadId = context.QueueItem.DownloadId,
                MediaKind = (int)MediaKind.Music,
                ReasonCode = "client-failed",
                RuleId = 9,
                Status = "failed",
                Checkpoint = "replacement-requested",
                RecoveryPath = "manual recovery"
            };
            context.Actions.Add(action);
            context.TrackedDownloads.Setup(x => x.Find("test-download")).Returns((TrackedDownload)null);

            context.Service.Process(Array.Empty<QueueItem>());

            action.Status.Should().Be("completed");
        }

        [Test]
        public void unstarted_journal_entry_pauses_when_its_rule_is_no_longer_eligible()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            var action = new HygieneAction
            {
                Id = 14,
                DownloadClientId = context.QueueItem.DownloadClientId,
                DownloadId = context.QueueItem.DownloadId,
                MediaKind = (int)MediaKind.Movies,
                ReasonCode = "client-failed",
                RuleId = 9,
                Status = "failed",
                Checkpoint = "prepared",
                RecoveryPath = "manual recovery"
            };
            context.Actions.Add(action);
            context.Decisions.Setup(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()))
                .Returns(new List<HygieneQueueAssessment> { new() { ReasonCode = "client-failed", Kind = MediaKind.Movies, RuleId = 9, WouldAct = false } });

            context.Service.Process(new[] { context.QueueItem });

            action.Status.Should().Be("paused");
            action.Checkpoint.Should().Be("prepared");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void unmapped_job_removal_never_calls_media_failure_or_replacement_and_is_not_replayed()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.QueueItem.RemoteRelease = null;
            context.TrackedDownload.RemoteRelease = null;
            context.TrackedDownload.Kind = null;
            context.Assessment.Kind = null;
            context.Config.SetupGet(x => x.HygieneProcessUnmappedQueueEnabled).Returns(true);
            context.Service.Process(new[] { context.QueueItem });
            context.Service.Process(new[] { context.QueueItem });
            var action = context.Actions.Should().ContainSingle().Which;
            action.WithoutContent.Should().BeTrue();
            action.Status.Should().Be("completed");
            action.SearchForReplacement.Should().BeFalse();
            action.ReplacementSearchStatus.Should().Be("skipped");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), false), Times.Once);
            context.FailedDownloads.Verify(x => x.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void unmapped_action_cannot_remove_a_job_that_gained_a_media_match()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.QueueItem.RemoteRelease = null;
            context.Config.SetupGet(x => x.HygieneProcessUnmappedQueueEnabled).Returns(true);
            context.Service.Process(new[] { context.QueueItem });
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("paused");
            context.DownloadClient.Verify(x => x.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void unmapped_removal_recovers_its_final_journal_write_without_repeating_client_or_media_actions(bool anotherClient)
        {
            var context = new ActionContext(MediaKind.Movies, true);
            var action = new HygieneAction
            {
                Id = 21, DownloadClientId = context.QueueItem.DownloadClientId, DownloadId = context.QueueItem.DownloadId,
                WithoutContent = true, ReasonCode = "client-failed", Status = "failed", Checkpoint = "client-removed",
                ClientRemovalStatus = "request-returned", SourceDeletionStatus = "unverified"
            };
            context.Actions.Add(action);
            TrackedDownload other = null;
            if (anotherClient)
            {
                other = new TrackedDownload
                {
                    DownloadClient = action.DownloadClientId + 1, DownloadItem = new DownloadClientItem { DownloadId = action.DownloadId }
                };
            }

            context.TrackedDownloads.Setup(item => item.Find(action.DownloadId)).Returns(other);
            context.Service.Process(Array.Empty<QueueItem>());
            action.Status.Should().Be("completed");
            action.ReplacementSearchStatus.Should().Be("skipped");
            action.ClientRemovalStatus.Should().Be("request-returned");
            action.SourceDeletionStatus.Should().Be("unverified");
            context.DownloadClient.Verify(item => item.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(item => item.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
            context.TrackedDownloads.Verify(item => item.StopTracking(It.IsAny<string>()), Times.Never);
        }

        [Test]
        public void content_action_rechecks_policy_after_listing_the_current_client_job()
        {
            var context = new ActionContext(MediaKind.Movies, true);
            context.UseContentAction(true);
            context.DownloadClient.Setup(item => item.GetItems()).Returns(() =>
            {
                context.ContentDecisions.Setup(item => item.Evaluate(It.IsAny<IEnumerable<QueueItem>>())).Returns(new List<HygieneContentAssessment>());
                return new[] { context.TrackedDownload.DownloadItem };
            });
            context.Service.Process(new[] { context.QueueItem });
            context.Actions.Should().ContainSingle().Which.Status.Should().Be("paused");
            context.DownloadClient.Verify(item => item.RemoveItem(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()), Times.Never);
            context.FailedDownloads.Verify(item => item.MarkAsFailed(It.IsAny<TrackedDownload>(), It.IsAny<bool>()), Times.Never);
        }

        private sealed class ActionContext
        {
            public List<HygieneAction> Actions { get; } = new();
            public bool GateEnabled { get; set; }
            public Mock<IConfigService> Config { get; } = new();
            public bool ContentEnabled { get; set; }
            public QueueItem QueueItem { get; }
            public TrackedDownload TrackedDownload { get; }
            public Mock<IDownloadClient> DownloadClient { get; } = new();
            public Mock<ITrackedDownloadService> TrackedDownloads { get; } = new();
            public Mock<IFailedDownloadService> FailedDownloads { get; } = new();
            public Mock<IManageCommandQueue> CommandQueue { get; } = new();
            public Mock<IDownloadHistoryService> DownloadHistory { get; } = new();
            public Mock<IHygieneQueueDecisionService> Decisions { get; } = new();
            public Mock<IHygieneContentDecisionService> ContentDecisions { get; } = new();
            public HygieneQueueAssessment Assessment { get; }
            public IHygieneQueueActionService Service { get; }

            public void UseContentAction(bool remove)
            {
                ContentEnabled = true;
                QueueItem.Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent;
                QueueItem.RemoteRelease = new NzbDrone.Core.Movies.Parser.Model.RemoteMovie
                {
                    Movie = new NzbDrone.Core.Movies.Movie { Id = 107 },
                    Release = new NzbDrone.Core.Parser.Model.ReleaseInfo
                    {
                        IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public
                    }
                };
                TrackedDownload.Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent;
                TrackedDownload.RemoteRelease = QueueItem.RemoteRelease;
                Assessment.WouldAct = false;
                ContentDecisions.Setup(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()))
                    .Returns((IEnumerable<QueueItem> items) => items.Any()
                        ? new List<HygieneContentAssessment>
                        {
                            new()
                            {
                                QueueId = QueueItem.Id,
                                Title = QueueItem.Title,
                                Status = remove ? "remove-download" : "skip-blocked-files",
                                WouldRemoveDownload = remove,
                                WouldAct = true,
                                BlockedFiles = new List<string> { "setup.exe" },
                                AllowedFiles = remove ? new List<string>() : new List<string> { "movie.mkv" }
                            }
                        }
                        : new List<HygieneContentAssessment>());
            }

            public ActionContext(MediaKind kind, bool gateEnabled, string reasonCode = "client-failed", IFailedDownloadService failedDownloadService = null, bool deleteFilesOnFailure = false, bool searchForReplacement = true, DownloadRemovalEvidence removalEvidence = null)
            {
                GateEnabled = gateEnabled;
                var isStalledOrSlow = reasonCode is "download-stalled" or "download-slow" or "download-unstable" or "download-metadata" or "download-warning";
                var clientItem = new DownloadClientItem
                {
                    DownloadId = "test-download",
                    DownloadClientDownloadingMetadata = reasonCode == "download-metadata",
                    DownloadClientStalled = reasonCode == "download-stalled",
                    DownloadRateBytesPerSecond = 1024,
                    TotalSize = 10000,
                    RemainingSize = 1000,
                    Status = isStalledOrSlow ? DownloadItemStatus.Downloading : DownloadItemStatus.Failed,
                    CanBeRemoved = !isStalledOrSlow,
                    DownloadClientInfo = new DownloadClientItemClientInfo
                    {
                        Id = 4,
                        Name = "synthetic",
                        Type = "qBittorrent",
                        Protocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent
                    }
                };
                QueueItem = new QueueItem
                {
                    Id = 12,
                    DownloadClientId = 4,
                    DownloadId = clientItem.DownloadId,
                    Title = "Synthetic recovery proof",
                    Status = isStalledOrSlow ? QueueStatus.Downloading : QueueStatus.Failed,
                    Protocol = isStalledOrSlow ? NzbDrone.Core.Indexers.DownloadProtocol.Torrent : NzbDrone.Core.Indexers.DownloadProtocol.Usenet,
                    RemoteRelease = kind switch
                    {
                        MediaKind.Movies => new NzbDrone.Core.Movies.Parser.Model.RemoteMovie { Movie = new NzbDrone.Core.Movies.Movie { Id = 107 } },
                        MediaKind.Tv => new NzbDrone.Core.Tv.Parser.Model.RemoteEpisode { Series = new Series { Id = 107 }, Episodes = new List<Episode> { new() { Id = 108 } } },
                        _ => new NzbDrone.Core.Music.Parser.Model.RemoteAlbum { Artist = new NzbDrone.Core.Music.Artist { Id = 107 }, Albums = new List<NzbDrone.Core.Music.Album> { new() { Id = 108 } } }
                    }
                };
                QueueItem.RemoteRelease.Release = new NzbDrone.Core.Parser.Model.ReleaseInfo { IndexerPrivacy = NzbDrone.Core.Indexers.IndexerPrivacy.Public };
                TrackedDownload = new TrackedDownload
                {
                    DownloadClient = 4,
                    DownloadItem = clientItem,
                    Kind = kind,
                    State = TrackedDownloadState.Downloading,
                    Protocol = isStalledOrSlow ? NzbDrone.Core.Indexers.DownloadProtocol.Torrent : NzbDrone.Core.Indexers.DownloadProtocol.Usenet,
                    RemoteRelease = QueueItem.RemoteRelease
                };

                var clientItems = new List<DownloadClientItem> { clientItem };
                DownloadClient.Setup(x => x.GetItems()).Returns(clientItems);
                if (removalEvidence != null)
                {
                    DownloadClient.As<IReportDownloadRemovalEvidence>()
                        .Setup(x => x.RemoveItemWithEvidence(It.IsAny<DownloadClientItem>(), It.IsAny<bool>()))
                        .Returns(removalEvidence);
                }

                DownloadClient.As<IHygieneFileClient>();
                DownloadClient.As<IHygieneCategoryClient>();
                var downloadProvider = new Mock<IProvideDownloadClient>();
                downloadProvider.Setup(x => x.Get(4)).Returns(DownloadClient.Object);
                TrackedDownloads.Setup(x => x.Find(clientItem.DownloadId)).Returns(TrackedDownload);
                Assessment = new HygieneQueueAssessment
                {
                    QueueId = QueueItem.Id,
                    DownloadClientId = QueueItem.DownloadClientId,
                    DownloadClient = "synthetic",
                    Kind = kind,
                    ReasonCode = reasonCode,
                    RuleId = 9,
                    Title = QueueItem.Title,
                    Eligible = true,
                    DeleteFilesOnFailure = deleteFilesOnFailure,
                    SearchForReplacement = searchForReplacement,
                    WouldAct = true
                };
                Decisions.Setup(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()))
                    .Returns((IEnumerable<QueueItem> queue) => queue.Any()
                        ? new List<HygieneQueueAssessment> { Assessment }
                        : new List<HygieneQueueAssessment>());
                var config = Config;
                config.SetupGet(x => x.HygieneActionsEnabled).Returns(() => GateEnabled);
                config.SetupGet(x => x.HygieneContentActionsEnabled).Returns(() => ContentEnabled);
                var actionRepository = new Mock<IHygieneActionRepository>();
                actionRepository.Setup(x => x.All()).Returns(() => Actions);
                actionRepository.Setup(x => x.FindIncomplete())
                    .Returns(() => Actions.Where(action => action.Status != "completed").ToList());
                actionRepository.Setup(x => x.FindLatest(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()))
                    .Returns((int clientId, string downloadId, string reasonCode) => Actions
                        .Where(action => action.DownloadClientId == clientId && action.DownloadId == downloadId && action.ReasonCode == reasonCode)
                        .OrderByDescending(action => action.Id)
                        .FirstOrDefault());
                actionRepository.Setup(x => x.FindByReplacementSearchCommandId(It.IsAny<int>()))
                    .Returns((int commandId) => Actions.Where(action => action.ReplacementSearchCommandId == commandId).ToList());
                actionRepository.Setup(x => x.Insert(It.IsAny<HygieneAction>())).Returns((HygieneAction action) =>
                {
                    action.Id = Actions.Count + 1;
                    Actions.Add(action);
                    return action;
                });
                actionRepository.Setup(x => x.Update(It.IsAny<HygieneAction>())).Returns((HygieneAction action) => action);

                ContentDecisions.Setup(x => x.Evaluate(It.IsAny<IEnumerable<QueueItem>>()))
                    .Returns(new List<HygieneContentAssessment>());
                Service = new HygieneQueueActionService(
                    Decisions.Object,
                    ContentDecisions.Object,
                    actionRepository.Object,
                    config.Object,
                    TrackedDownloads.Object,
                    downloadProvider.Object,
                    failedDownloadService ?? FailedDownloads.Object,
                    CommandQueue.Object,
                    DownloadHistory.Object,
                    new Mock<IHygieneConnectivityService>().Object,
                    new Mock<IHygieneEventService>().Object,
                    TestLogger);
            }
        }
    }
}
