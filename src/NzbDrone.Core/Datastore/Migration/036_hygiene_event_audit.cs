using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(36)]
    public class hygiene_event_audit : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("HygieneEvents")
                .WithColumn("DeduplicationKey").AsString(64).NotNullable()
                .WithColumn("EventType").AsString().NotNullable()
                .WithColumn("Reason").AsString().Nullable()
                .WithColumn("MediaKind").AsInt32().NotNullable()
                .WithColumn("ReferenceId").AsInt32().NotNullable()
                .WithColumn("Count").AsInt32().NotNullable()
                .WithColumn("Grabbed").AsInt32().NotNullable()
                .WithColumn("Upgrades").AsInt32().NotNullable()
                .WithColumn("DurationSeconds").AsDouble().Nullable()
                .WithColumn("DryRun").AsBoolean().NotNullable()
                .WithColumn("OccurredAt").AsDateTimeOffset().NotNullable()
                .WithColumn("NotificationStatus").AsString().NotNullable();
            Create.Index("IX_HygieneEvents_Key").OnTable("HygieneEvents").OnColumn("DeduplicationKey").Ascending().WithOptions().Unique();
            Create.Index("IX_HygieneEvents_Time").OnTable("HygieneEvents").OnColumn("OccurredAt").Descending();
            Alter.Table("HygieneImportRescues").AddColumn("Notified").AsBoolean().NotNullable().WithDefaultValue(false);
            Execute.Sql("UPDATE \"HygieneImportRescues\" SET \"Notified\" = true WHERE \"Status\" = 'confirmed'");
            Alter.Table("Notifications").AddColumn("HygieneEvents").AsString().NotNullable().WithDefaultValue("[]");
        }
    }
}
