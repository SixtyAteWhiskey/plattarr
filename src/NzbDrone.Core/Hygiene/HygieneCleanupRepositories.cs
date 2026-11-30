using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneSeedingRuleRepository : IBasicRepository<HygieneSeedingRule>
    {
    }

    public class HygieneSeedingRuleRepository : BasicRepository<HygieneSeedingRule>, IHygieneSeedingRuleRepository
    {
        public HygieneSeedingRuleRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    public interface IHygieneCleanupClientRepository : IBasicRepository<HygieneCleanupClient>
    {
    }

    public class HygieneCleanupClientRepository : BasicRepository<HygieneCleanupClient>, IHygieneCleanupClientRepository
    {
        public HygieneCleanupClientRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }

    public interface IHygieneCleanupActionRepository : IBasicRepository<HygieneCleanupAction>
    {
        List<HygieneCleanupAction> Recent(int limit, int before, bool pendingOnly);
        List<HygieneCleanupAction> Pending();
    }

    public class HygieneCleanupActionRepository : BasicRepository<HygieneCleanupAction>, IHygieneCleanupActionRepository
    {
        private const string PendingFilter = "(\"Status\" IN ('prepared', 'requested', 'review', 'purging', 'restoring', 'quarantined') OR (\"Status\" = 'completed' AND \"SourceDeletionStatus\" IN ('still-present', 'unverified')))";

        public HygieneCleanupActionRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<HygieneCleanupAction> Pending() => Query(Builder().Where(PendingFilter));

        public List<HygieneCleanupAction> Recent(int limit, int before, bool pendingOnly)
        {
            var builder = Builder().Where("(@before <= 0 OR \"Id\" < @before)", new { before });
            if (pendingOnly)
            {
                builder.Where(PendingFilter);
            }

            return Query(builder.OrderBy("\"Id\" DESC LIMIT @limit", new { limit = Math.Clamp(limit, 1, 100) }));
        }
    }

    public interface IHygieneDeadStateRepository : IBasicRepository<HygieneDeadState>
    {
    }

    public class HygieneDeadStateRepository : BasicRepository<HygieneDeadState>, IHygieneDeadStateRepository
    {
        public HygieneDeadStateRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }
    }
}
