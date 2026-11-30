using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Movies.Search
{
    public class ProactiveMovieUpgradeCommand : Command
    {
        public override int ProactiveMediaKind => 1;
        public override bool IsProactiveSearch => true;
        public override bool SendUpdatesToClient => true;
    }
}
