using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Tv.Search
{
    public class ProactiveTvSearchService : IExecute<ProactiveTvSearchCommand>
    {
        private readonly IHygieneSearchRunner _runner;

        public ProactiveTvSearchService(IHygieneSearchRunner runner)
        {
            _runner = runner;
        }

        public void Execute(ProactiveTvSearchCommand message)
        {
            message.GrabbedCount = _runner.Run("tv-missing").Grabbed;
        }
    }
}
