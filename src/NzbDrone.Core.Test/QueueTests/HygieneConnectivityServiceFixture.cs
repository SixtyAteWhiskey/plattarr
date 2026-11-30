using System;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneConnectivityServiceFixture : CoreTest<HygieneConnectivityService>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IConfigService>().SetupGet(config => config.HygieneConnectivityCheckUrl).Returns("https://connectivity.example.test/check");
        }

        [Test]
        public void disabled_probe_makes_no_network_request()
        {
            Subject.IsUnavailable(true).Should().BeFalse();
            Mocker.GetMock<IHttpClient>().Verify(client => client.Get(It.IsAny<HttpRequest>()), Times.Never);
        }

        [TestCase(HttpStatusCode.OK, false)]
        [TestCase(HttpStatusCode.NoContent, false)]
        [TestCase(HttpStatusCode.Redirect, true)]
        [TestCase(HttpStatusCode.Forbidden, true)]
        [TestCase(HttpStatusCode.ServiceUnavailable, true)]
        public void only_successful_bounded_public_requests_pass(HttpStatusCode status, bool unavailable)
        {
            Mocker.GetMock<IConfigService>().SetupGet(config => config.HygieneConnectivityCheckEnabled).Returns(true);
            Mocker.GetMock<IHttpClient>().Setup(client => client.Get(It.IsAny<HttpRequest>()))
                .Returns<HttpRequest>(request => new HttpResponse(request, new HttpHeader(), Array.Empty<byte>(), status));

            Subject.IsUnavailable().Should().Be(unavailable);
            Subject.IsUnavailable().Should().Be(unavailable);
            Mocker.GetMock<IHttpClient>().Verify(
                client => client.Get(It.Is<HttpRequest>(request => request.PublicDestinationOnly && !request.AllowAutoRedirect && request.MaximumResponseBytes == 65536 && request.RequestTimeout == TimeSpan.FromSeconds(5))),
                Times.Once);

            Subject.IsUnavailable(true).Should().Be(unavailable);
            Mocker.GetMock<IHttpClient>().Verify(client => client.Get(It.IsAny<HttpRequest>()), Times.Exactly(2));
        }

        [Test]
        public void timeout_holds_cleanup_and_configuration_changes_invalidate_the_cache()
        {
            Mocker.GetMock<IConfigService>().SetupGet(config => config.HygieneConnectivityCheckEnabled).Returns(true);
            Mocker.GetMock<IHttpClient>().Setup(client => client.Get(It.IsAny<HttpRequest>())).Throws<TimeoutException>();
            Subject.IsUnavailable().Should().BeTrue();
            Mocker.GetMock<IConfigService>().SetupGet(config => config.HygieneConnectivityCheckUrl).Returns("https://other.example.test/check");
            Subject.IsUnavailable().Should().BeTrue();
            Mocker.GetMock<IHttpClient>().Verify(client => client.Get(It.IsAny<HttpRequest>()), Times.Exactly(2));
        }

        [TestCase("file:///tmp/check")]
        [TestCase("https://user:pass@example.test/check")]
        [TestCase("https://example.test/#fragment")]
        [TestCase(null)]
        public void invalid_urls_are_rejected(string url)
        {
            FluentActions.Invoking(() => HygieneConnectivityService.Validate(url)).Should().Throw<ArgumentException>();
        }
    }
}
