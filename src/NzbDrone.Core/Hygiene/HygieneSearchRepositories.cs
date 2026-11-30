using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneSearchAttemptRepository : IBasicRepository<HygieneSearchAttempt>
    {
        List<HygieneSearchAttempt> Recent(int before, int limit, string scope, string contentKind);
        List<HygieneSearchAttempt> Interrupted();
    }

    public class HygieneSearchAttemptRepository : BasicRepository<HygieneSearchAttempt>, IHygieneSearchAttemptRepository
    {
        public HygieneSearchAttemptRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<HygieneSearchAttempt> Recent(int before, int limit, string scope, string contentKind) => Query(Builder()
            .Where("(@before = 0 OR \"Id\" < @before) AND (@scope IS NULL OR \"Scope\" = @scope) AND (@contentKind IS NULL OR \"ContentKind\" = @contentKind)", new { before, scope, contentKind })
            .OrderBy("\"Id\" DESC LIMIT @limit", new { limit }));

        public List<HygieneSearchAttempt> Interrupted() => Query(item => item.Outcome == "searching");
    }

    public interface IHygieneSearchPolicyRepository : IBasicRepository<HygieneSearchPolicy>
    {
    }

    public class HygieneSearchPolicyRepository : BasicRepository<HygieneSearchPolicy>, IHygieneSearchPolicyRepository
    {
        public HygieneSearchPolicyRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    public interface IHygieneSearchCycleRepository : IBasicRepository<HygieneSearchCycle>
    {
    }

    public class HygieneSearchCycleRepository : BasicRepository<HygieneSearchCycle>, IHygieneSearchCycleRepository
    {
        public HygieneSearchCycleRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    public interface IHygieneSearchItemStateRepository : IBasicRepository<HygieneSearchItemState>
    {
    }

    public class HygieneSearchItemStateRepository : BasicRepository<HygieneSearchItemState>, IHygieneSearchItemStateRepository
    {
        public HygieneSearchItemStateRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }
}
