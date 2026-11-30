using System;
using System.Linq;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneSearchCommand : Command
    {
        public string Scope { get; set; }
        public override bool IsProactiveSearch => true;
        public override int ProactiveMediaKind => HygieneSearchSelection.Scopes.Contains(Scope) ? (int)HygieneSearchSettings.Kind(Scope) : 0;
    }

    public class HygieneSearchCommandExecutor : IExecute<HygieneSearchCommand>
    {
        private readonly IHygieneSearchRunner _runner;

        public HygieneSearchCommandExecutor(IHygieneSearchRunner runner)
        {
            _runner = runner;
        }

        public void Execute(HygieneSearchCommand message)
        {
            if (!HygieneSearchSelection.Scopes.Contains(message.Scope))
            {
                throw new ArgumentException("Unknown search scope.");
            }

            message.GrabbedCount = _runner.Run(message.Scope).Grabbed;
        }
    }
}
