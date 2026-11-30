using System;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class HygieneEventAuditFixture : MigrationTest<hygiene_event_audit>
    {
        [Test]
        public void migration_preserves_existing_notifications_without_subscribing_or_reannouncing_old_imports()
        {
            using var connection = WithDapperMigrationTestDb(migration =>
            {
                migration.Insert.IntoTable("Notifications").Row(new
                {
                    Name = "Fixture", OnGrab = true, OnDownload = false, OnRename = false, Settings = "{}", Implementation = "Webhook"
                });
                foreach (var status in new[] { "confirmed", "requested" })
                {
                    migration.Insert.IntoTable("HygieneImportRescues").Row(new
                    {
                        DownloadClientId = 1, DownloadId = "fixture-" + status, MediaKind = 1, RuleId = 1,
                        TargetIds = "[1]", CandidateFingerprint = "fixture", Status = status, Attempts = 1,
                        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                    });
                }
            });
            connection.QuerySingle<string>("SELECT \"HygieneEvents\" FROM \"Notifications\"").Should().Be("[]");
            connection.QuerySingle<bool>("SELECT \"OnGrab\" FROM \"Notifications\"").Should().BeTrue();
            connection.QuerySingle<bool>("SELECT \"Notified\" FROM \"HygieneImportRescues\" WHERE \"Status\" = 'confirmed'").Should().BeTrue();
            connection.QuerySingle<bool>("SELECT \"Notified\" FROM \"HygieneImportRescues\" WHERE \"Status\" = 'requested'").Should().BeFalse();
            connection.QuerySingle<int>("SELECT COUNT(*) FROM \"HygieneEvents\"").Should().Be(0);
        }
    }
}
