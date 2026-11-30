using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Xml.Linq;
using FluentAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Http;
using NzbDrone.Core.Download.Clients;
using NzbDrone.Core.Download.Clients.Deluge;
using NzbDrone.Core.Download.Clients.RTorrent;
using NzbDrone.Core.Download.Clients.Transmission;
using NzbDrone.Core.Download.Clients.UTorrent;

namespace NzbDrone.Core.Test.Download.DownloadClientTests
{
    [TestFixture]
    public class HygieneClientProtocolFixture
    {
        private readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private Mock<IHttpClient> _http;
        private List<HttpRequest> _requests;
        private CacheManager _cache;

        [SetUp]
        public void Setup()
        {
            _http = new Mock<IHttpClient>(MockBehavior.Strict);
            _requests = new List<HttpRequest>();
            _cache = new CacheManager();
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void deluge_negotiates_legacy_and_plural_stop_resume_methods(bool plural, bool stopped)
        {
            var method = (stopped ? "core.pause_torrent" : "core.resume_torrent") + (plural ? "s" : string.Empty);
            Respond(request =>
            {
                var rpc = JObject.Parse(request.GetContent());
                var name = (string)rpc["method"];
                return name == "system.listMethods" ? "{\"result\":[\"" + method + "\"],\"error\":null}" : "{\"result\":true,\"error\":null}";
            });

            new DelugeProxy(_cache, _http.Object, _logger).SetStopped("abc", stopped, new DelugeSettings { Host = "127.0.0.1" });

            var command = JObject.Parse(_requests.Last().GetContent());
            command.Value<string>("method").Should().Be(method);
            command["params"][0].Values<string>().Should().Equal("abc");
            _requests.Count(request => JObject.Parse(request.GetContent()).Value<string>("method") == method).Should().Be(1);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void deluge_file_inventory_rejects_missing_priorities(bool complete)
        {
            Respond(request => JObject.Parse(request.GetContent()).Value<string>("method") == "core.get_torrent_status"
                ? "{\"result\":{\"files\":[{\"index\":0,\"path\":\"Movie/movie.mkv\"},{\"index\":1,\"path\":\"Movie/setup.exe\"}],\"file_priorities\":" + (complete ? "[1,0]" : "[1]") + "},\"error\":null}"
                : "{\"result\":true,\"error\":null}");
            var proxy = new DelugeProxy(_cache, _http.Object, _logger);
            if (complete)
            {
                proxy.GetHygieneFiles("abc", new DelugeSettings { Host = "127.0.0.1" }).Select(file => (file.Index, file.Priority)).Should().Equal((0, 1), (1, 0));
            }
            else
            {
                FluentActions.Invoking(() => proxy.GetHygieneFiles("abc", new DelugeSettings { Host = "127.0.0.1" })).Should().Throw<DownloadClientException>();
            }
        }

        [TestCase(false, "torrent-start")]
        [TestCase(true, "torrent-stop")]
        public void transmission_authenticates_then_sends_one_scoped_stop_or_resume(bool stopped, string method)
        {
            TransmissionResponse("{}");
            new TransmissionProxy(_cache, _http.Object, _logger).SetStopped("abc", stopped, new TransmissionSettings { Host = "127.0.0.1" });
            var request = _requests.Last();
            var rpc = JObject.Parse(request.GetContent());
            rpc.Value<string>("method").Should().Be(method);
            rpc["arguments"]["ids"].Values<string>().Should().Equal("abc");
            request.Headers.GetSingleValue("X-Transmission-Session-Id").Should().Be("fixture-session");
            _requests.Should().HaveCount(2);
        }

        [Test]
        public void transmission_skips_only_the_explicit_file_indexes()
        {
            TransmissionResponse("{}");
            new TransmissionProxy(_cache, _http.Object, _logger).SkipFiles("abc", new[] { 1, 3 }, new TransmissionSettings { Host = "127.0.0.1" });
            var rpc = JObject.Parse(_requests.Last().GetContent());
            rpc.Value<string>("method").Should().Be("torrent-set");
            rpc["arguments"]["ids"].Values<string>().Should().Equal("abc");
            rpc["arguments"]["files-unwanted"].Values<int>().Should().Equal(1, 3);
            rpc["arguments"]["files-wanted"].Should().BeNull();
        }

        [TestCase("{\"torrents\":[]}")]
        [TestCase("{\"torrents\":[{\"files\":[{\"name\":\"a\"}],\"fileStats\":[]}]}")]
        [TestCase("{\"torrents\":[{\"files\":[{\"name\":\"a\"}],\"fileStats\":[{}]}]}")]
        public void transmission_incomplete_file_snapshots_cannot_authorize_skipping(string arguments)
        {
            TransmissionResponse(arguments);
            FluentActions.Invoking(() => new TransmissionProxy(_cache, _http.Object, _logger).GetHygieneFiles("abc", new TransmissionSettings { Host = "127.0.0.1" }))
                .Should().Throw<DownloadClientException>();
        }

        [TestCase(true, "d.stop")]
        [TestCase(false, "d.start")]
        public void rtorrent_stop_resume_is_scoped_to_the_requested_hash(bool stopped, string method)
        {
            Respond(_ => "<methodResponse><params><param><value><i4>0</i4></value></param></params></methodResponse>");
            new RTorrentProxy(_http.Object).SetStopped("abc", stopped, new RTorrentSettings { Host = "127.0.0.1" });
            var rpc = XDocument.Parse(_requests.Single().GetContent());
            rpc.Descendants("methodName").Single().Value.Should().Be(method);
            rpc.Descendants("param").Select(parameter => parameter.Value).Should().Equal("abc");
        }

        [Test]
        public void rtorrent_skip_sets_each_file_then_applies_priorities_once()
        {
            Respond(_ => "<methodResponse><params><param><value><i4>0</i4></value></param></params></methodResponse>");
            new RTorrentProxy(_http.Object).SkipFiles("abc", new[] { 1, 3 }, new RTorrentSettings { Host = "127.0.0.1" });
            var calls = _requests.Select(request => XDocument.Parse(request.GetContent())).ToList();
            calls.Select(call => call.Descendants("methodName").Single().Value).Should().Equal("f.priority.set", "f.priority.set", "d.update_priorities");
            calls[0].Descendants("param").Select(parameter => parameter.Value).Should().Equal("abc:f1", "0");
            calls[1].Descendants("param").Select(parameter => parameter.Value).Should().Equal("abc:f3", "0");
        }

        [Test]
        public void utorrent_skip_uses_repeated_file_parameters_and_does_not_remove_data()
        {
            Respond(request => request.Url.FullUri.Contains("token.html", StringComparison.Ordinal) ? "<html><div>fixture-token</div></html>" : "{}");
            new UTorrentProxy(_cache, _http.Object, _logger).SkipFiles("abc", new[] { 1, 3 }, new UTorrentSettings { Host = "127.0.0.1" });
            var query = System.Web.HttpUtility.ParseQueryString(new Uri(_requests.Last().Url.FullUri).Query);
            query["action"].Should().Be("setprio");
            query["hash"].Should().Be("abc");
            query["p"].Should().Be("0");
            query.GetValues("f").Should().Equal("1", "3");
            _requests.Should().HaveCount(2);
        }

        [TestCase("{\"files\":[\"other-hash\",[[\"a\",1,1,1]]]}")]
        [TestCase("{\"files\":[\"abc\",[[\"a\",1,1]]]}")]
        public void utorrent_file_response_must_match_hash_and_include_priorities(string response)
        {
            Respond(request => request.Url.FullUri.Contains("token.html", StringComparison.Ordinal) ? "<html><div>fixture-token</div></html>" : response);
            FluentActions.Invoking(() => new UTorrentProxy(_cache, _http.Object, _logger).GetHygieneFiles("abc", new UTorrentSettings { Host = "127.0.0.1" }))
                .Should().Throw<DownloadClientException>();
        }

        private void Respond(Func<HttpRequest, string> response)
        {
            _http.Setup(client => client.Execute(It.IsAny<HttpRequest>())).Returns<HttpRequest>(request =>
            {
                _requests.Add(request);
                return new HttpResponse(request, new HttpHeader(), response(request));
            });
        }

        private void TransmissionResponse(string arguments)
        {
            _http.Setup(client => client.Execute(It.IsAny<HttpRequest>())).Returns<HttpRequest>(request =>
            {
                _requests.Add(request);
                return request.ContentData == null
                    ? new HttpResponse(request, new HttpHeader { { "X-Transmission-Session-Id", "fixture-session" } }, "", HttpStatusCode.Conflict)
                    : new HttpResponse(request, new HttpHeader(), "{\"result\":\"success\",\"arguments\":" + arguments + "}");
            });
        }
    }
}
