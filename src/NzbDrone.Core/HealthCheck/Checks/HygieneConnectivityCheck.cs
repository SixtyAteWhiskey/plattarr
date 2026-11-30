using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Localization;

namespace NzbDrone.Core.HealthCheck.Checks
{
    [CheckOn(typeof(ConfigSavedEvent))]
    public class HygieneConnectivityCheck : HealthCheckBase
    {
        private readonly IHygieneConnectivityService _connectivity;

        public HygieneConnectivityCheck(IHygieneConnectivityService connectivity, ILocalizationService localizationService)
            : base(localizationService)
        {
            _connectivity = connectivity;
        }

        public override HealthCheck Check() => _connectivity.IsUnavailable()
            ? new HealthCheck(GetType(), HealthCheckResult.Warning, HealthCheckReason.HygieneInternetUnavailable, _localizationService.GetLocalizedString("HygieneInternetUnavailableMessage"))
            : new HealthCheck(GetType());
    }
}
