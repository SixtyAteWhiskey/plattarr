using System.Net;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Notifications;
using NzbDrone.Core.Notifications.Notifiarr;

namespace NzbDrone.Core.Test.NotificationTests
{
    [TestFixture]
    public class NotifiarrHygieneFixture
    {
        private Mock<IHttpClient> _http;
        private NotifiarrProxy _proxy;
        private NotifiarrSettings _settings;
        private HttpRequest _request;

        [SetUp]
        public void Setup()
        {
            _http = new Mock<IHttpClient>(MockBehavior.Strict);
            _proxy = new NotifiarrProxy(_http.Object, LogManager.GetCurrentClassLogger());
            _settings = new NotifiarrSettings { APIKey = "fixture-api-key", HygieneChannelId = "123456789012345678" };
            _request = null;
            _http.Setup(client => client.Post(It.IsAny<HttpRequest>())).Returns<HttpRequest>(request =>
            {
                _request = request;
                return new HttpResponse(request, new HttpHeader(), "{}");
            });
        }

        [Test]
        public void hygiene_uses_passthrough_with_channel_and_header_authentication()
        {
            _proxy.SendHygiene(new HygieneNotificationMessage { EventId = 42, Title = "Cycle complete", Message = "Two searches completed." }, _settings);

            _request.Url.FullUri.Should().Be("https://notifiarr.com/api/v1/notification/passthrough");
            _request.Headers.GetSingleValue("X-API-Key").Should().Be(_settings.APIKey);
            var payload = JObject.Parse(_request.GetContent());
            payload["notification"]["event"].Value<string>().Should().Be("42");
            payload["notification"]["name"].Value<string>().Should().Be("Plattarr Hygiene");
            payload["discord"]["ids"]["channel"].Value<string>().Should().Be(_settings.HygieneChannelId);
            payload["discord"]["text"]["title"].Value<string>().Should().Be("Cycle complete");
            payload["discord"]["text"]["description"].Value<string>().Should().Be("Two searches completed.");
            _request.GetContent().Should().NotContain(_settings.APIKey);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("0")]
        [TestCase("-1")]
        [TestCase("https://example.test/channel")]
        public void missing_or_invalid_channel_never_sends(string channel)
        {
            _settings.HygieneChannelId = channel;
            FluentActions.Invoking(() => _proxy.SendHygiene(new HygieneNotificationMessage(), _settings)).Should().Throw<NotifiarrException>();
            _http.Verify(client => client.Post(It.IsAny<HttpRequest>()), Times.Never());
        }

        [TestCase(HttpStatusCode.BadRequest)]
        [TestCase(HttpStatusCode.Unauthorized)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        public void rejected_delivery_is_not_reported_as_success(HttpStatusCode status)
        {
            _http.Setup(client => client.Post(It.IsAny<HttpRequest>())).Returns<HttpRequest>(request => throw new HttpException(new HttpResponse(request, new HttpHeader(), "rejected", status)));
            FluentActions.Invoking(() => _proxy.SendHygiene(new HygieneNotificationMessage(), _settings)).Should().Throw<NotifiarrException>();
        }
    }
}
