using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class HygieneSearchCyclesFixture : MigrationTest<hygiene_search_cycles>
    {
        [Test]
        public void migration_preserves_schedules_and_starts_with_empty_search_state()
        {
            using var connection = WithDapperMigrationTestDb(migration =>
            {
                migration.Insert.IntoTable("Config").Row(new { Key = "proactivemoviesearchenabled", Value = "True" });
                migration.Insert.IntoTable("Config").Row(new { Key = "proactivetvsearchintervalminutes", Value = "120" });
            });
            foreach (var table in new[] { "HygieneSearchPolicies", "HygieneSearchCycles", "HygieneSearchItemStates", "HygieneSearchAttempts" })
            {
                connection.QuerySingle<int>($"SELECT COUNT(*) FROM \"{table}\"").Should().Be(0);
            }

            connection.QuerySingle<string>("SELECT \"Value\" FROM \"Config\" WHERE \"Key\" = 'proactivemoviesearchenabled'").Should().Be("True");
            connection.QuerySingle<string>("SELECT \"Value\" FROM \"Config\" WHERE \"Key\" = 'proactivetvsearchintervalminutes'").Should().Be("120");
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"Config\" WHERE \"Key\" IN ('proactivetvupgradeenabled', 'proactivemusicupgradeenabled')").Should().Be(0);
        }
    }
}
