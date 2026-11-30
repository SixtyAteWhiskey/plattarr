using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Music.Search
{
    public class ProactiveMusicSearchService : IExecute<ProactiveMusicSearchCommand>
    {
        private readonly IHygieneSearchRunner _runner;

        public ProactiveMusicSearchService(IHygieneSearchRunner runner)
        {
            _runner = runner;
        }

        public void Execute(ProactiveMusicSearchCommand message)
        {
            message.GrabbedCount = _runner.Run("music-missing").Grabbed;
        }
    }
}
