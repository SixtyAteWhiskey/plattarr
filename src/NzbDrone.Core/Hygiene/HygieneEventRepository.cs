using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dapper;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneEventRepository : IBasicRepository<HygieneEventEntry>
    {
        HygieneEventEntry FindKey(string key);
        List<HygieneEventEntry> Recent(int before, int limit, bool includeJobs);
        List<HygieneEventAggregate> Aggregate(DateTime since, bool includeDryRun);
        void DeleteBefore(DateTime cutoff);
        List<HygieneEventEntry> Pending();
    }

    public class HygieneEventRepository : BasicRepository<HygieneEventEntry>, IHygieneEventRepository
    {
        private readonly IMainDatabase _mainDatabase;

        public HygieneEventRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
            _mainDatabase = database;
        }

        public HygieneEventEntry FindKey(string key) => Query(item => item.DeduplicationKey == key).SingleOrDefault();

        public List<HygieneEventEntry> Recent(int before, int limit, bool includeJobs) =>
            Query(Builder().Where("(@before = 0 OR \"Id\" < @before) AND (@includeJobs OR \"EventType\" <> 'JobCompleted')", new { before, includeJobs })
                .OrderBy("\"Id\" DESC LIMIT @limit", new { limit }));

        public List<HygieneEventEntry> Pending() => Query(item => item.NotificationStatus == "pending" || item.NotificationStatus == "sending");

        public void DeleteBefore(DateTime cutoff) => Delete(item => item.OccurredAt < cutoff);

        public List<HygieneEventAggregate> Aggregate(DateTime since, bool includeDryRun)
        {
            using var connection = _mainDatabase.OpenConnection();

            // SQLite returns MAX(datetime) as text rather than a typed timestamp.
            // Keep that conversion local; ordinary timestamp columns use the shared UTC handler.
            return connection.Query<(string EventType, string Reason, int MediaKind, long Events, long Count, long Grabbed, long Upgrades, object LastOccurredAt)>(
                "SELECT \"EventType\", \"Reason\", \"MediaKind\", COUNT(*) AS \"Events\", SUM(\"Count\") AS \"Count\", " +
                "SUM(\"Grabbed\") AS \"Grabbed\", SUM(\"Upgrades\") AS \"Upgrades\", MAX(\"OccurredAt\") AS \"LastOccurredAt\" " +
                "FROM \"HygieneEvents\" WHERE \"OccurredAt\" >= @since AND (@includeDryRun OR NOT \"DryRun\") " +
                "GROUP BY \"EventType\", \"Reason\", \"MediaKind\"",
                new { since, includeDryRun }).Select(row => new HygieneEventAggregate
                {
                    EventType = row.EventType, Reason = row.Reason, MediaKind = row.MediaKind, Events = row.Events,
                    Count = row.Count, Grabbed = row.Grabbed, Upgrades = row.Upgrades,
                    LastOccurredAt = row.LastOccurredAt is DateTime timestamp ? DateTime.SpecifyKind(timestamp, DateTimeKind.Utc) :
                        DateTime.Parse((string)row.LastOccurredAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
                }).ToList();
        }
    }
}
