using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class HygieneOrderedQueueRulesFixture : MigrationTest<hygiene_ordered_queue_rules>
    {
        [Test]
        public void existing_rules_keep_defaults_and_same_scope_ranges_can_be_saved()
        {
            using var connection = WithDapperMigrationTestDb(migration => migration.Insert.IntoTable("HygieneRules").Row(new
            {
                ReasonCode = "download-stalled", MediaKind = 1, DownloadClientId = 0,
                Enabled = true, StrikeLimit = 3, StrikeIntervalMinutes = 5
            }));
            var rule = connection.QuerySingle<(string Name, int Priority, string AppliesTo, int Enabled, string PrivateTorrentAction)>(
                "SELECT \"Name\", \"Priority\", \"AppliesTo\", \"Enabled\", \"PrivateTorrentAction\" FROM \"HygieneRules\"");
            rule.Should().Be((string.Empty, 0, "all", 1, "hold"));
            connection.Execute("INSERT INTO \"HygieneRules\" (\"ReasonCode\", \"MediaKind\", \"DownloadClientId\", \"Enabled\", \"StrikeLimit\", \"StrikeIntervalMinutes\", \"Name\", \"Priority\", \"MinimumCompletionPercent\") VALUES ('download-stalled', 1, 0, 0, 5, 5, 'Almost finished', 10, 90)");
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"HygieneRules\"").Should().Be(2);
        }
    }
}
