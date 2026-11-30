using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Movies.Search
{
    public class MissingMoviesSearchCommand : Command
    {
        public override int ProactiveMediaKind => 1;
        public override bool IsProactiveSearch => Trigger == CommandTrigger.Scheduled;
        public override bool SendUpdatesToClient => true;
        public string FilterKey { get; set; }
        public string FilterValue { get; set; }
    }
}
