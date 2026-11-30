using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneHealthServiceFixture : DbTest
    {
        private Mock<IDownloadClient> _client;
        private HygieneClientHealthCache _cache;

        [SetUp]
        public void SetUp()
        {
            var folder = TestFolderInfo.AppDataFolder;
            Directory.CreateDirectory(folder);
            Mocker.GetMock<IAppFolderInfo>().SetupGet(item => item.StartUpFolder).Returns(folder);
            _client = new Mock<IDownloadClient>();
            _client.SetupGet(item => item.Definition).Returns(new DownloadClientDefinition { Id = 4, Name = "private-label" });
            _client.SetupGet(item => item.Name).Returns("FixtureClient");
            Mocker.GetMock<IProvideDownloadClient>().Setup(item => item.GetDownloadClients(It.IsAny<bool>())).Returns(new List<IDownloadClient> { _client.Object });
            _cache = new HygieneClientHealthCache();
            Mocker.SetConstant<IHygieneClientHealthCache>(_cache);
        }

        [TestCase(true, true)]
        [TestCase(false, false)]
        public void readiness_uses_observed_client_health_without_network_requests(bool available, bool ready)
        {
            _cache.Record(4, available, 12);
            var result = Mocker.Resolve<HygieneHealthService>().Snapshot();
            result.Ready.Should().Be(ready);
            result.Database.Should().Be("ready");
            result.FileSystem.Should().Be("ready");
            result.DownloadClients.Should().ContainSingle().Which.Type.Should().Be("FixtureClient");
            _client.Verify(item => item.GetItems(), Times.Never);
        }

        [Test]
        public void unobserved_client_is_not_assumed_healthy()
        {
            var result = Mocker.Resolve<HygieneHealthService>().Snapshot();
            result.Ready.Should().BeFalse();
            result.DownloadClients.Single().Status.Should().Be("not-yet-checked");
        }

        [Test]
        public void disconnected_network_prevents_readiness_even_when_client_api_works()
        {
            _cache.Record(4, true, 12);
            _cache.RecordNetwork(4, false);
            Mocker.Resolve<HygieneHealthService>().Snapshot().Ready.Should().BeFalse();
        }
    }
}
