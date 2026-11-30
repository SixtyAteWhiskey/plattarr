using System;
using System.Diagnostics;
using System.Linq;
using NLog;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Localization;
using NzbDrone.Core.ThingiProvider.Events;

namespace NzbDrone.Core.HealthCheck.Checks
{
    [CheckOn(typeof(ProviderAddedEvent<IDownloadClient>))]
    [CheckOn(typeof(ProviderUpdatedEvent<IDownloadClient>))]
    [CheckOn(typeof(ProviderDeletedEvent<IDownloadClient>))]
    [CheckOn(typeof(ProviderStatusChangedEvent<IDownloadClient>))]
    public class DownloadClientCheck : HealthCheckBase
    {
        private readonly IProvideDownloadClient _downloadClientProvider;
        private readonly Logger _logger;
        private readonly IHygieneClientHealthCache _health;

        public DownloadClientCheck(IProvideDownloadClient downloadClientProvider, ILocalizationService localizationService, IHygieneClientHealthCache health, Logger logger)
            : base(localizationService)
        {
            _downloadClientProvider = downloadClientProvider;
            _logger = logger;
            _health = health;
        }

        public override HealthCheck Check()
        {
            var downloadClients = _downloadClientProvider.GetDownloadClients().ToList();

            if (!downloadClients.Any())
            {
                return new HealthCheck(GetType(),
                    HealthCheckResult.Warning,
                    HealthCheckReason.DownloadClientCheckNoneAvailable,
                    _localizationService.GetLocalizedString("DownloadClientCheckNoneAvailableMessage"),
                    "#no-download-client-is-available");
            }

            foreach (var downloadClient in downloadClients)
            {
                var timer = Stopwatch.StartNew();
                try
                {
                    downloadClient.GetItems();
                    _health.Record(downloadClient.Definition?.Id ?? 0, true, timer.Elapsed.TotalMilliseconds);
                }
                catch (Exception ex)
                {
                    _health.Record(downloadClient.Definition?.Id ?? 0, false, timer.Elapsed.TotalMilliseconds);
                    _logger.Debug(ex, "Unable to communicate with {0}", downloadClient.Definition.Name);

                    return new HealthCheck(GetType(),
                        HealthCheckResult.Error,
                        HealthCheckReason.DownloadClientCheckUnableToCommunicate,
                        _localizationService.GetLocalizedString("DownloadClientCheckUnableToReadItemsMessage"),
                        "#unable-to-communicate-with-download-client");
                }
            }

            return new HealthCheck(GetType());
        }
    }
}
