using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Music.Search
{
    public class ProactiveMusicSearchCommand : Command
    {
        public override int ProactiveMediaKind => 3;
        public override bool IsProactiveSearch => true;
        public override bool SendUpdatesToClient => true;
    }
}
