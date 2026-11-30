using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class HygieneDownloadCleanupFixture : MigrationTest<hygiene_download_cleanup>
    {
        [Test]
        public void migration_adds_empty_cleanup_tables_without_enabling_actions_or_rewriting_existing_rules()
        {
            using var connection = WithDapperMigrationTestDb(migration =>
            {
                migration.Insert.IntoTable("Config").Row(new { Key = "hygieneactionsenabled", Value = "False" });
            });
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"HygieneSeedingRules\"").Should().Be(0);
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"HygieneCleanupClients\"").Should().Be(0);
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"HygieneCleanupActions\"").Should().Be(0);
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"HygieneDeadStates\"").Should().Be(0);
            connection.QuerySingle<string>("SELECT \"Value\" FROM \"Config\" WHERE \"Key\" = 'hygieneactionsenabled'").Should().Be("False");
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"Config\" WHERE \"Key\" = 'hygienecleanupenabled'").Should().Be(0);
        }
    }
}
