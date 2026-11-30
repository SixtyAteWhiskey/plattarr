using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Tv.Search
{
    public class ProactiveTvUpgradeCommand : Command
    {
        public override bool IsProactiveSearch => true;
        public override int ProactiveMediaKind => 2;
    }

    public class ProactiveTvUpgradeService : IExecute<ProactiveTvUpgradeCommand>
    {
        private readonly IHygieneSearchRunner _runner;

        public ProactiveTvUpgradeService(IHygieneSearchRunner runner)
        {
            _runner = runner;
        }

        public void Execute(ProactiveTvUpgradeCommand message)
        {
            message.GrabbedCount = _runner.Run("tv-upgrades").Grabbed;
        }
    }
}
