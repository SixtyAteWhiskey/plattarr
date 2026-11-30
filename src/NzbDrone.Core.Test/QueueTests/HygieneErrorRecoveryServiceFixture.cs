using System;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Movies.Parser.Model;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneErrorRecoveryServiceFixture : CoreTest<HygieneErrorRecoveryService>
    {
        private Mock<IDownloadClient> _client;
        private QueueItem _item;
        private DownloadClientItem _fresh;
        private HygieneRule _rule;
        private HygieneQueueState _state;

        [SetUp]
        public void SetUp()
        {
            _client = new Mock<IDownloadClient>();
            _client.As<IHygieneTransferClient>();
            _fresh = new DownloadClientItem { DownloadId = "fixture", DownloadClientErrored = true };
            _client.Setup(x => x.GetItems()).Returns(new[] { _fresh });
            Mocker.GetMock<IProvideDownloadClient>().Setup(x => x.Get(4)).Returns(_client.Object);
            Mocker.GetMock<IConfigService>().SetupGet(x => x.HygieneActionsEnabled).Returns(true);
            Mocker.GetMock<IConfigService>().SetupGet(x => x.HygieneResumeErroredEnabled).Returns(true);
            _item = new QueueItem
            {
                DownloadClientId = 4, DownloadId = "fixture", Protocol = DownloadProtocol.Torrent, DownloadClientErrored = true,
                RemoteRelease = new RemoteMovie { Release = new ReleaseInfo { IndexerPrivacy = IndexerPrivacy.Public } }
            };
            _rule = new HygieneRule { Id = 7, Enabled = true, StrikeLimit = 3 };
            _state = new HygieneQueueState { Strikes = 1, ReasonCode = "client-failed" };
        }

        [Test]
        public void persisted_strike_below_limit_can_request_one_resume()
        {
            Subject.OnStrike(_item, _rule, _state);
            _client.As<IHygieneTransferClient>().Verify(x => x.SetHygieneStopped("fixture", false), Times.Once);
        }

        [TestCase("disabled")]
        [TestCase("limit")]
        [TestCase("private")]
        [TestCase("unknown")]
        [TestCase("ignored")]
        [TestCase("internet")]
        [TestCase("client-network")]
        [TestCase("recovered")]
        public void resume_is_held_when_safeguard_changes(string reason)
        {
            switch (reason)
            {
                case "disabled": Mocker.GetMock<IConfigService>().SetupGet(x => x.HygieneResumeErroredEnabled).Returns(false); break;
                case "limit": _state.Strikes = 3; break;
                case "private": _item.RemoteRelease.Release.IndexerPrivacy = IndexerPrivacy.Private; break;
                case "unknown": _item.RemoteRelease.Release = null; break;
                case "ignored": _rule.IgnoredDownloads = "fixture"; break;
                case "internet": Mocker.GetMock<IHygieneConnectivityService>().Setup(x => x.IsUnavailable(true)).Returns(true); break;
                case "client-network": _fresh.DownloadClientNetworkUnavailable = true; break;
                case "recovered": _fresh.DownloadClientErrored = false; break;
            }

            Subject.OnStrike(_item, _rule, _state);
            _client.As<IHygieneTransferClient>().Verify(x => x.SetHygieneStopped(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public void client_failure_does_not_throw_or_repeat_the_resume_request()
        {
            _client.Setup(x => x.GetItems()).Throws(new InvalidOperationException("private fixture error"));
            Action action = () => Subject.OnStrike(_item, _rule, _state);
            action.Should().NotThrow();
            _client.As<IHygieneTransferClient>().Verify(x => x.SetHygieneStopped(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}
