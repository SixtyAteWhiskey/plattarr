using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Movies.Search
{
    public class ProactiveMovieUpgradeService : IExecute<ProactiveMovieUpgradeCommand>
    {
        private readonly IHygieneSearchRunner _runner;

        public ProactiveMovieUpgradeService(IHygieneSearchRunner runner)
        {
            _runner = runner;
        }

        public void Execute(ProactiveMovieUpgradeCommand message)
        {
            message.GrabbedCount = _runner.Run("movies-upgrades").Grabbed;
        }
    }
}
