using System;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneConnectivityService
    {
        bool IsUnavailable(bool fresh = false);
    }

    public class HygieneConnectivityService : IHygieneConnectivityService
    {
        private readonly IConfigService _config;
        private readonly IHttpClient _http;
        private readonly object _lock = new();
        private DateTime _checkedAt;
        private string _checkedUrl;
        private bool _unavailable;

        public HygieneConnectivityService(IConfigService config, IHttpClient http)
        {
            _config = config;
            _http = http;
        }

        public static void Validate(string url)
        {
            if (url == null || url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            {
                throw new ArgumentException("Connectivity URL must be an HTTP or HTTPS URL without credentials or a fragment.");
            }
        }

        public bool IsUnavailable(bool fresh = false)
        {
            if (!_config.HygieneConnectivityCheckEnabled)
            {
                return false;
            }

            lock (_lock)
            {
                var url = _config.HygieneConnectivityCheckUrl;
                if (!fresh && url == _checkedUrl && DateTime.UtcNow - _checkedAt < TimeSpan.FromSeconds(20))
                {
                    return _unavailable;
                }

                _unavailable = true;
                try
                {
                    Validate(url);
                    var response = _http.Get(new HttpRequest(url)
                    {
                        PublicDestinationOnly = true,
                        AllowAutoRedirect = false,
                        RequestTimeout = TimeSpan.FromSeconds(5),
                        MaximumResponseBytes = 65536,
                        LogHttpError = false,
                        LogResponseContent = false,
                        SuppressHttpError = true,
                        StoreResponseCookie = false,
                        IgnorePersistentCookies = true
                    });
                    _unavailable = (int)response.StatusCode is < 200 or >= 300;
                }
                catch (Exception)
                {
                    // Failure holds cleanup. Never put configured URLs or response bodies in logs.
                }

                _checkedUrl = url;
                _checkedAt = DateTime.UtcNow;
                return _unavailable;
            }
        }
    }
}
