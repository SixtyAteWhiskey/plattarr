using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.ThingiProvider.Events;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneCleanupServiceFixture
    {
        private Mock<IHygieneSeedingRuleRepository> _rules;
        private Mock<IHygieneCleanupClientRepository> _settings;
        private Mock<IHygieneCleanupActionRepository> _actions;
        private Mock<IHygieneDeadStateRepository> _dead;
        private Mock<IProvideDownloadClient> _provider;
        private Mock<ITrackedDownloadService> _tracked;
        private Mock<IConfigService> _config;
        private Mock<IHygieneConnectivityService> _connectivity;
        private Mock<IHygieneScheduleService> _schedules;
        private Mock<IHygieneCleanupFileSystem> _files;
        private Mock<IDownloadClient> _client;
        private Mock<IHygieneTransferClient> _transfer;
        private List<HygieneTransfer> _inventory;
        private List<HygieneCleanupAction> _journal;
        private List<HygieneDeadState> _states;
        private HygieneCleanupClient _setting;
        private HygieneSeedingRule _rule;
        private HygieneCleanupService _service;
        private string _root;
        private string _orphan;
        private List<HygieneFileStamp> _manifest;

        [SetUp]
        public void Setup()
        {
            _root = Path.Combine(Path.GetTempPath(), "plattarr-cleanup-fixture", "downloads");
            _orphan = Path.Combine(_root, "orphan.mkv");
            _rules = new Mock<IHygieneSeedingRuleRepository>();
            _settings = new Mock<IHygieneCleanupClientRepository>();
            _actions = new Mock<IHygieneCleanupActionRepository>();
            _dead = new Mock<IHygieneDeadStateRepository>();
            _provider = new Mock<IProvideDownloadClient>();
            _tracked = new Mock<ITrackedDownloadService>();
            _config = new Mock<IConfigService>();
            _connectivity = new Mock<IHygieneConnectivityService>();
            _schedules = new Mock<IHygieneScheduleService>();
            _files = new Mock<IHygieneCleanupFileSystem>();
            _client = new Mock<IDownloadClient>();
            _transfer = _client.As<IHygieneTransferClient>();
            _client.SetupGet(client => client.Definition).Returns(new DownloadClientDefinition { Id = 1, Name = "Test client" });
            _provider.Setup(provider => provider.GetDownloadClients(It.IsAny<bool>())).Returns(new[] { _client.Object });
            _provider.Setup(provider => provider.Get(1)).Returns(_client.Object);
            _transfer.SetupGet(client => client.SupportsHygieneTags).Returns(true);
            _inventory = new List<HygieneTransfer>
            {
                new() { DownloadId = "HASH", Title = "Test torrent", Category = "movies", IsPrivate = false, Completed = true, Ratio = 3, SeedingSeconds = 86400, ContentPath = Path.Combine(_root, "claimed.mkv") }
            };
            _transfer.Setup(client => client.GetHygieneTransfers()).Returns(() => _inventory);
            _setting = new HygieneCleanupClient { Id = 1, Enabled = true, DownloadClientId = 1, ScanRoots = _root, QuarantineRoot = Path.Combine(Path.GetDirectoryName(_root), "quarantine") };
            _rule = new HygieneSeedingRule { Id = 1, Name = "Retention", Enabled = true, Categories = "movies" };
            _rules.Setup(repository => repository.All()).Returns(() => new[] { _rule });
            _settings.Setup(repository => repository.All()).Returns(() => new[] { _setting });
            _journal = new List<HygieneCleanupAction>();
            _actions.Setup(repository => repository.All()).Returns(() => _journal);
            _actions.Setup(repository => repository.Pending()).Returns(() => _journal);
            _actions.Setup(repository => repository.Recent(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<bool>())).Returns(() => _journal.OrderByDescending(action => action.Id).ToList());
            _actions.Setup(repository => repository.Find(It.IsAny<int>())).Returns((int id) => _journal.SingleOrDefault(action => action.Id == id));
            _actions.Setup(repository => repository.Insert(It.IsAny<HygieneCleanupAction>())).Returns((HygieneCleanupAction action) =>
            {
                action.Id = _journal.Count + 1;
                _journal.Add(action);
                return action;
            });
            _actions.Setup(repository => repository.Update(It.IsAny<HygieneCleanupAction>())).Returns((HygieneCleanupAction action) => action);
            _states = new List<HygieneDeadState>();
            _dead.Setup(repository => repository.All()).Returns(() => _states);
            _dead.Setup(repository => repository.Insert(It.IsAny<HygieneDeadState>())).Returns((HygieneDeadState state) =>
            {
                state.Id = _states.Count + 1;
                _states.Add(state);
                return state;
            });
            _dead.Setup(repository => repository.Update(It.IsAny<HygieneDeadState>())).Returns((HygieneDeadState state) => state);
            _dead.Setup(repository => repository.Delete(It.IsAny<int>())).Callback((int id) => _states.RemoveAll(state => state.Id == id));
            _tracked.Setup(service => service.GetTrackedDownloads()).Returns(new List<TrackedDownload>());
            _config.SetupGet(config => config.HygieneActionsEnabled).Returns(true);
            _config.SetupGet(config => config.HygieneCleanupEnabled).Returns(true);
            _config.SetupGet(config => config.HygieneCleanupIntervalMinutes).Returns(60);
            _files.Setup(files => files.Candidates(It.IsAny<string>())).Returns(() => new List<string> { _orphan });
            _manifest = new List<HygieneFileStamp> { new() { RelativePath = ".", FileId = "inode", Volume = "device", Links = 1, Length = 100, Modified = DateTime.UtcNow.AddDays(-3).Ticks } };
            _files.Setup(files => files.Snapshot(It.IsAny<string>())).Returns(() => _manifest);
            _service = new HygieneCleanupService(_rules.Object, _settings.Object, _actions.Object, _dead.Object, _provider.Object, _tracked.Object, _config.Object, _connectivity.Object, _schedules.Object, _files.Object, new Mock<IHygieneEventService>().Object, NLog.LogManager.GetCurrentClassLogger());
        }

        [Test]
        public void scheduled_cleanup_does_not_inspect_clients_before_due_time()
        {
            _schedules.Setup(x => x.IsCustom("cleanup")).Returns(true);
            _service.Execute(new HygieneCleanupCommand { Trigger = CommandTrigger.Scheduled });
            _transfer.Verify(x => x.GetHygieneTransfers(), Times.Never);
        }

        [Test]
        public void manual_cleanup_bypasses_timing_and_preserves_action_gate()
        {
            _schedules.Setup(x => x.IsCustom("cleanup")).Returns(true);
            _config.SetupGet(x => x.HygieneActionsEnabled).Returns(false);
            _service.Execute(new HygieneCleanupCommand { Trigger = CommandTrigger.Manual });
            _schedules.Verify(x => x.TryAcquire(It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
            _transfer.Verify(x => x.GetHygieneTransfers(), Times.AtLeastOnce);
            _actions.Verify(x => x.Insert(It.IsAny<HygieneCleanupAction>()), Times.Never);
        }

        [Test]
        public void scheduled_cleanup_claims_its_slot_before_holding_for_connectivity()
        {
            _schedules.Setup(x => x.IsCustom("cleanup")).Returns(true);
            _schedules.Setup(x => x.TryAcquire("cleanup", It.IsAny<DateTime>())).Returns(true);
            _connectivity.Setup(x => x.IsUnavailable(true)).Returns(true);
            _service.Execute(new HygieneCleanupCommand { Trigger = CommandTrigger.Scheduled });
            _schedules.Verify(x => x.TryAcquire("cleanup", It.IsAny<DateTime>()), Times.Once);
            _transfer.Verify(x => x.GetHygieneTransfers(), Times.Never);
        }

        private HygieneCleanupCandidate Candidate(string operation) => _service.Preview().Candidates.Single(candidate => candidate.Operation == operation);

        [Test]
        public void preview_is_read_only_and_each_action_gate_is_required()
        {
            Candidate("stop").WouldAct.Should().BeTrue();
            _config.SetupGet(config => config.HygieneActionsEnabled).Returns(false);
            Candidate("stop").Eligible.Should().BeTrue();
            Candidate("stop").WouldAct.Should().BeFalse();
            _service.Execute(new HygieneCleanupCommand());
            _transfer.Verify(client => client.SetHygieneStopped(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            _actions.Verify(repository => repository.Insert(It.IsAny<HygieneCleanupAction>()), Times.Never);
            _files.Verify(files => files.Move(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public void stop_request_is_verified_and_not_replayed_when_observation_is_uncertain()
        {
            var key = Candidate("stop").Key;
            _service.Run(key).Status.Should().Be("requested");
            _service.Run(key).Status.Should().Be("requested");
            _transfer.Verify(client => client.SetHygieneStopped("HASH", true), Times.Once);
            _inventory[0].Stopped = true;
            _service.Journal().Single().Status.Should().Be("completed");
        }

        [Test]
        public void connectivity_failure_after_preview_prevents_the_client_request()
        {
            var key = Candidate("stop").Key;
            _connectivity.Setup(service => service.IsUnavailable(true)).Returns(true);
            Action act = () => _service.Run(key);
            act.Should().Throw<ArgumentException>();
            _transfer.Verify(client => client.SetHygieneStopped(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void changed_client_observation_at_the_action_boundary_cancels_the_request()
        {
            var key = Candidate("stop").Key;
            var reads = 0;
            _transfer.Setup(client => client.GetHygieneTransfers()).Returns(() =>
            {
                if (++reads >= 2)
                {
                    _inventory[0].Ratio = 0;
                }

                return _inventory;
            });
            _service.Run(key).Status.Should().Be("cancelled");
            _transfer.Verify(client => client.SetHygieneStopped(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void any_unavailable_client_protects_orphans_and_source_files()
        {
            _setting.OrphanEnabled = true;
            _rule.Action = "delete";
            _rule.DeleteSourceFiles = true;
            var unavailable = new Mock<IDownloadClient>();
            unavailable.SetupGet(client => client.Definition).Returns(new DownloadClientDefinition { Id = 2, Name = "Unavailable" });
            _provider.Setup(provider => provider.GetDownloadClients(It.IsAny<bool>())).Returns(new[] { _client.Object, unavailable.Object });
            Candidate("quarantine").Eligible.Should().BeFalse();
            Candidate("delete").Eligible.Should().BeFalse();
        }

        [Test]
        public void another_category_and_cross_client_claims_protect_files()
        {
            _setting.OrphanEnabled = true;
            _inventory.Add(new HygieneTransfer { DownloadId = "CROSSSEED", Category = "other-app", ContentPath = _orphan });
            Candidate("quarantine").Reason.Should().Contain("still claims");
            var other = new Mock<IDownloadClient>();
            other.SetupGet(client => client.Definition).Returns(new DownloadClientDefinition { Id = 2, Name = "Other" });
            other.As<IHygieneInventoryClient>().Setup(client => client.GetHygieneTransfers()).Returns(new List<HygieneTransfer> { _inventory[1] });
            _inventory.RemoveAt(1);
            _provider.Setup(provider => provider.GetDownloadClients(It.IsAny<bool>())).Returns(new[] { _client.Object, other.Object });
            Candidate("quarantine").Eligible.Should().BeFalse();
        }

        [Test]
        public void hardlinks_young_files_exclusions_and_pending_imports_hold_source_changes()
        {
            _setting.OrphanEnabled = true;
            _manifest[0].Links = 2;
            Candidate("quarantine").Reason.Should().Contain("Hardlinked");
            _manifest[0].Links = 1;
            _manifest[0].Modified = DateTime.UtcNow.Ticks;
            Candidate("quarantine").Reason.Should().Contain("newer");
            _manifest[0].Modified = DateTime.UtcNow.AddDays(-3).Ticks;
            _setting.ExcludePatterns = "*.mkv";
            Candidate("quarantine").Reason.Should().Contain("exclusion");
            _rule.Action = "delete";
            _tracked.Setup(service => service.GetTrackedDownloads()).Returns(new List<TrackedDownload>
            {
                new() { State = TrackedDownloadState.Importing, DownloadItem = new DownloadClientItem { DownloadId = "HASH" } }
            });
            Candidate("delete").Reason.Should().Contain("import");
        }

        [Test]
        public void accepted_client_removal_does_not_claim_source_deletion()
        {
            _rule.Action = "delete";
            _rule.DeleteSourceFiles = true;
            _files.Setup(files => files.Exists(_inventory[0].ContentPath)).Returns(true);
            _client.Setup(client => client.RemoveItem(It.IsAny<DownloadClientItem>(), true)).Callback(() => _inventory.Clear());
            var action = _service.Run(Candidate("delete").Key);
            action.Status.Should().Be("completed");
            action.ClientRemovalStatus.Should().Be("observed-removed");
            action.SourceDeletionStatus.Should().Be("still-present");
        }

        [Test]
        public void interrupted_quarantine_is_reconciled_without_replaying_the_move()
        {
            _setting.OrphanEnabled = true;
            _files.Setup(files => files.Move(_orphan, It.IsAny<string>())).Callback((string source, string destination) =>
            {
                _files.Setup(files => files.Exists(source)).Returns(false);
                _files.Setup(files => files.Exists(destination)).Returns(true);
                throw new IOException("interrupted after rename");
            });
            var action = _service.Run(Candidate("quarantine").Key);
            action.Status.Should().Be("review");
            _service.Journal().Single().Status.Should().Be("quarantined");
            _files.Verify(files => files.Move(_orphan, It.IsAny<string>()), Times.Once);
            _files.Verify(files => files.Purge(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<HygieneFileStamp>>()), Times.Never);
        }

        [Test]
        public void quarantine_restore_does_not_overwrite_an_existing_destination()
        {
            _setting.OrphanEnabled = true;
            var action = _service.Run(Candidate("quarantine").Key);
            action.Status.Should().Be("quarantined");
            _files.Setup(files => files.Exists(_orphan)).Returns(true);
            Action restore = () => _service.Restore(action.Id);
            restore.Should().Throw<ArgumentException>();
            _files.Verify(files => files.Move(action.QuarantinePath, _orphan), Times.Never);
        }

        [Test]
        public void changed_quarantine_content_cannot_be_purged()
        {
            _setting.OrphanEnabled = true;
            var action = _service.Run(Candidate("quarantine").Key);
            _manifest[0].FileId = "replacement-inode";
            Action purge = () => _service.Purge(action.Id);
            purge.Should().Throw<ArgumentException>();
            _files.Verify(files => files.Purge(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<HygieneFileStamp>>()), Times.Never);
        }

        [Test]
        public void dead_strikes_are_durable_and_increment_once_per_interval()
        {
            _setting.DeadEnabled = true;
            _setting.DeadCategories = "movies";
            _setting.DeadTarget = "dead";
            _inventory[0].Seeders = 0;
            _inventory[0].TrackerUnregistered = false;
            _config.SetupGet(config => config.HygieneActionsEnabled).Returns(false);
            _service.Preview();
            _states.Should().BeEmpty();
            _service.Execute(new HygieneCleanupCommand());
            _service.Execute(new HygieneCleanupCommand());
            _states.Single().Strikes.Should().Be(1);
            _states[0].LastObservedAt = DateTime.UtcNow.AddHours(-2);
            _service.Execute(new HygieneCleanupCommand());
            _states.Single().Strikes.Should().Be(2);
            _inventory[0].Seeders = 5;
            _service.Execute(new HygieneCleanupCommand());
            _states.Should().BeEmpty();
        }

        [Test]
        public void deleting_a_client_removes_its_cleanup_configuration_but_preserves_the_journal()
        {
            _rule.DownloadClientId = 1;
            _journal.Add(new HygieneCleanupAction { Id = 1, DownloadClientId = 1, Status = "quarantined" });
            _service.Handle(new ProviderDeletedEvent<IDownloadClient>(1));
            _settings.Verify(repository => repository.Delete(_setting.Id), Times.Once);
            _rules.Verify(repository => repository.Delete(_rule.Id), Times.Once);
            _actions.Verify(repository => repository.Delete(It.IsAny<int>()), Times.Never);
            _journal.Should().HaveCount(1);
        }

        [Test]
        public void malformed_inventory_does_not_make_any_file_an_orphan()
        {
            _setting.OrphanEnabled = true;
            _inventory[0].ContentPath = "relative-path";
            var result = _service.Preview();
            result.Clients.Single().Available.Should().BeFalse();
            result.Candidates.Should().BeEmpty();
        }
    }
}
