using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Music.Search
{
    public class ProactiveMusicUpgradeCommand : Command
    {
        public override bool IsProactiveSearch => true;
        public override int ProactiveMediaKind => 3;
    }

    public class ProactiveMusicUpgradeService : IExecute<ProactiveMusicUpgradeCommand>
    {
        private readonly IHygieneSearchRunner _runner;

        public ProactiveMusicUpgradeService(IHygieneSearchRunner runner)
        {
            _runner = runner;
        }

        public void Execute(ProactiveMusicUpgradeCommand message)
        {
            message.GrabbedCount = _runner.Run("music-upgrades").Grabbed;
        }
    }
}
