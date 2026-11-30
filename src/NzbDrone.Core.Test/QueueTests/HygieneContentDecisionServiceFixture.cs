using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Movies.Parser.Model;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneContentDecisionServiceFixture
    {
        private Mock<IConfigService> _config;
        private Mock<IProvideDownloadClient> _clients;
        private Mock<IHygieneListSource> _sources;
        private Mock<IHygieneActionRepository> _actions;
        private Mock<IDownloadHistoryService> _history;
        private Mock<IDownloadClient> _client;
        private HygieneContentDecisionService _service;

        [SetUp]
        public void SetUp()
        {
            _config = new Mock<IConfigService>();
            _clients = new Mock<IProvideDownloadClient>();
            _sources = new Mock<IHygieneListSource>();
            _actions = new Mock<IHygieneActionRepository>();
            _history = new Mock<IDownloadHistoryService>();
            _client = new Mock<IDownloadClient>();
            _config.SetupGet(x => x.HygieneContentInspectionEnabled).Returns(true);
            _config.SetupGet(x => x.HygieneContentActionsEnabled).Returns(true);
            _config.SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            _config.SetupGet(x => x.HygieneContentListType).Returns("blocklist");
            _sources.Setup(x => x.Load(It.IsAny<string>(), It.IsAny<string>())).Returns("*.exe");
            _client.As<IHygieneFileClient>().Setup(x => x.GetHygieneFileNames("hash"))
                .Returns(new List<string> { "Movie/movie.mkv", "Movie/setup.exe" });
            _client.As<IHygieneFileClient>().SetupGet(x => x.CanSkipHygieneFiles).Returns(true);
            _client.As<IHygieneFileClient>().SetupGet(x => x.CanUseHygieneAllowlist).Returns(true);
            _clients.Setup(x => x.Get(4)).Returns(_client.Object);
            _service = new HygieneContentDecisionService(
                _config.Object,
                _clients.Object,
                _sources.Object,
                _actions.Object,
                _history.Object);
        }

        [Test]
        public void network_outage_holds_otherwise_eligible_content_actions()
        {
            var item = Item(IndexerPrivacy.Public);
            item.DownloadClientNetworkUnavailable = true;

            var assessment = _service.Evaluate(new[] { item }).Should().ContainSingle().Which;

            assessment.WouldAct.Should().BeFalse();
            assessment.ActionExplanation.Should().Contain("network connection");
        }

        [Test]
        public void media_override_uses_its_own_list_and_leaves_other_media_on_shared_list()
        {
            _config.SetupGet(x => x.HygieneContentMediaPolicies).Returns("[{\"mediaKind\":1,\"enabled\":true,\"patterns\":\"*.mkv\",\"listType\":\"allowlist\"}]");
            _sources.Setup(x => x.Load("*.mkv", "")).Returns("*.mkv");
            var movie = Item(IndexerPrivacy.Public);
            var tv = Item(IndexerPrivacy.Public);
            tv.RemoteRelease = null;
            tv.Kind = NzbDrone.Core.Modules.MediaKind.Tv;
            _sources.Setup(x => x.Load(null, null)).Returns("*.txt");

            var result = _service.Evaluate(new[] { movie, tv });

            result[0].BlockedFiles.Should().ContainSingle().Which.Should().Be("Movie/setup.exe");
            result[0].WouldAct.Should().BeTrue();
            result[1].BlockedFiles.Should().BeEmpty();
            result[1].WouldAct.Should().BeFalse();
        }

        [Test]
        public void disabled_media_override_does_not_contact_the_download_client()
        {
            _config.SetupGet(x => x.HygieneContentMediaPolicies).Returns("[{\"mediaKind\":1,\"enabled\":false}]");

            var result = _service.Evaluate(new[] { Item(IndexerPrivacy.Public) }).Should().ContainSingle().Subject;

            result.Status.Should().Be("inspection-disabled");
            result.WouldAct.Should().BeFalse();
            _clients.Verify(x => x.Get(It.IsAny<int>()), Times.Never);
        }

        [TestCase("invalid-json")]
        [TestCase("[{\"mediaKind\":1,\"enabled\":false},{\"mediaKind\":1,\"enabled\":false}]")]
        public void corrupt_or_ambiguous_saved_override_holds_instead_of_falling_back(string policies)
        {
            _config.SetupGet(x => x.HygieneContentMediaPolicies).Returns(policies);

            var result = _service.Evaluate(new[] { Item(IndexerPrivacy.Public) }).Should().ContainSingle().Subject;

            result.Status.Should().Be("patterns-unavailable");
            result.WouldAct.Should().BeFalse();
            _clients.Verify(x => x.Get(It.IsAny<int>()), Times.Never);
        }

        [Test]
        public void mixed_public_torrent_is_eligible_to_skip_one_file()
        {
            var assessment = _service.Evaluate(new[] { Item(IndexerPrivacy.Public) }).Should().ContainSingle().Which;

            assessment.Status.Should().Be("skip-blocked-files");
            assessment.WouldAct.Should().BeTrue();
            assessment.BlockedFiles.Should().ContainSingle().Which.Should().Be("Movie/setup.exe");
        }

        [Test]
        public void private_torrent_is_held_even_with_content_actions_enabled()
        {
            var assessment = _service.Evaluate(new[] { Item(IndexerPrivacy.Private) }).Should().ContainSingle().Which;

            assessment.WouldAct.Should().BeFalse();
            assessment.ActionExplanation.Should().Contain("Private or unverified");
        }

        [Test]
        public void client_without_unpackaged_file_names_cannot_apply_an_allowlist()
        {
            _config.SetupGet(x => x.HygieneContentListType).Returns("allowlist");
            _client.As<IHygieneFileClient>().SetupGet(x => x.CanUseHygieneAllowlist).Returns(false);
            _sources.Setup(x => x.Load(It.IsAny<string>(), It.IsAny<string>())).Returns("*.mkv");

            var assessment = _service.Evaluate(new[] { Item(IndexerPrivacy.Public) }).Should().ContainSingle().Which;

            assessment.Status.Should().Be("unsupported-allowlist");
            assessment.WouldAct.Should().BeFalse();
            assessment.WouldRemoveDownload.Should().BeFalse();
        }

        [Test]
        public void unavailable_patterns_hold_without_reading_client()
        {
            _sources.Setup(x => x.Load(It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new System.IO.IOException());

            var assessment = _service.Evaluate(new[] { Item(IndexerPrivacy.Public) }).Should().ContainSingle().Which;

            assessment.Status.Should().Be("patterns-unavailable");
            assessment.WouldAct.Should().BeFalse();
            _clients.Verify(x => x.Get(It.IsAny<int>()), Times.Never);
        }

        [TestCase("skip-files", false, true)]
        [TestCase("skip-files", true, false)]
        [TestCase("remove", true, true)]
        public void private_content_policy_separates_file_skipping_from_whole_removal(string policy, bool remove, bool expected)
        {
            _config.SetupGet(x => x.HygieneContentPrivateAction).Returns(policy);
            _config.SetupGet(x => x.HygieneContentDeleteIfAnyFileBlocked).Returns(remove);
            _service.Evaluate(new[] { Item(IndexerPrivacy.Private) }).Should().ContainSingle().Which.WouldAct.Should().Be(expected);
        }

        [Test]
        public void content_ignore_overrides_private_removal_opt_in()
        {
            _config.SetupGet(x => x.HygieneContentPrivateAction).Returns("remove");
            _config.SetupGet(x => x.HygieneContentIgnoredDownloads).Returns("hash");
            _service.Evaluate(new[] { Item(IndexerPrivacy.Private) }).Should().ContainSingle().Which.WouldAct.Should().BeFalse();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void unmapped_content_requires_separate_opt_in_and_known_privacy(bool enabled)
        {
            var item = Item(IndexerPrivacy.Public);
            item.RemoteRelease = null;
            item.HygieneIsPrivate = false;
            _config.SetupGet(x => x.HygieneProcessUnmappedContentEnabled).Returns(enabled);
            _service.Evaluate(new[] { item }).Should().ContainSingle().Which.WouldAct.Should().Be(enabled);
            item.HygieneIsPrivate = null;
            _service.Evaluate(new[] { item }).Should().ContainSingle().Which.WouldAct.Should().BeFalse();
        }

        private static NzbDrone.Core.Queue.Queue Item(IndexerPrivacy privacy)
        {
            return new NzbDrone.Core.Queue.Queue
            {
                Id = 10,
                DownloadClientId = 4,
                DownloadId = "hash",
                Protocol = DownloadProtocol.Torrent,
                RemoteRelease = new RemoteMovie { Movie = new NzbDrone.Core.Movies.Movie { Id = 5 }, Release = new ReleaseInfo { IndexerPrivacy = privacy } }
            };
        }
    }
}
