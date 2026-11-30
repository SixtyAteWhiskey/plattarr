using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Tv.Search
{
    public class ProactiveTvSearchCommand : Command
    {
        public override int ProactiveMediaKind => 2;
        public override bool IsProactiveSearch => true;
    }
}
