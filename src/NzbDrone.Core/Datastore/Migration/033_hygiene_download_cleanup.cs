using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(33)]
    public class hygiene_download_cleanup : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("HygieneSeedingRules")
                .WithColumn("Name").AsString().Nullable()
                .WithColumn("Enabled").AsBoolean().NotNullable()
                .WithColumn("Priority").AsInt32().NotNullable()
                .WithColumn("DownloadClientId").AsInt32().NotNullable()
                .WithColumn("Categories").AsString().Nullable()
                .WithColumn("TrackerPatterns").AsString().Nullable()
                .WithColumn("TagsAny").AsString().Nullable()
                .WithColumn("TagsAll").AsString().Nullable()
                .WithColumn("Privacy").AsString().Nullable()
                .WithColumn("MaxRatio").AsDouble().NotNullable()
                .WithColumn("MinSeedHours").AsDouble().NotNullable()
                .WithColumn("MaxSeedHours").AsDouble().NotNullable()
                .WithColumn("MinSeeders").AsInt32().NotNullable()
                .WithColumn("InactiveDays").AsDouble().NotNullable()
                .WithColumn("Action").AsString().Nullable()
                .WithColumn("DeleteSourceFiles").AsBoolean().NotNullable();

            Create.TableForModel("HygieneCleanupClients")
                .WithColumn("DownloadClientId").AsInt32().NotNullable()
                .WithColumn("Enabled").AsBoolean().NotNullable()
                .WithColumn("IgnoredDownloads").AsString().Nullable()
                .WithColumn("UnlinkedEnabled").AsBoolean().NotNullable()
                .WithColumn("UnlinkedCategories").AsString().Nullable()
                .WithColumn("UnlinkedTarget").AsString().Nullable()
                .WithColumn("UnlinkedUseTag").AsBoolean().NotNullable()
                .WithColumn("IgnoredLinkRoots").AsString().Nullable()
                .WithColumn("DeadEnabled").AsBoolean().NotNullable()
                .WithColumn("DeadCategories").AsString().Nullable()
                .WithColumn("DeadTarget").AsString().Nullable()
                .WithColumn("DeadUseTag").AsBoolean().NotNullable()
                .WithColumn("DeadStrikeLimit").AsInt32().NotNullable()
                .WithColumn("OrphanEnabled").AsBoolean().NotNullable()
                .WithColumn("ScanRoots").AsString().Nullable()
                .WithColumn("QuarantineRoot").AsString().Nullable()
                .WithColumn("ExcludePatterns").AsString().Nullable()
                .WithColumn("MinimumAgeHours").AsInt32().NotNullable()
                .WithColumn("PurgeAfterHours").AsInt32().Nullable();

            Create.TableForModel("HygieneCleanupActions")
                .WithColumn("DownloadClientId").AsInt32().NotNullable()
                .WithColumn("DownloadId").AsString().Nullable()
                .WithColumn("RuleId").AsInt32().Nullable()
                .WithColumn("Title").AsString().Nullable()
                .WithColumn("Operation").AsString().Nullable()
                .WithColumn("Status").AsString().Nullable()
                .WithColumn("Reason").AsString().Nullable()
                .WithColumn("RecoveryPath").AsString().Nullable()
                .WithColumn("SourcePath").AsString().Nullable()
                .WithColumn("QuarantinePath").AsString().Nullable()
                .WithColumn("Manifest").AsString().Nullable()
                .WithColumn("ClientRemovalStatus").AsString().Nullable()
                .WithColumn("SourceDeletionStatus").AsString().Nullable()
                .WithColumn("CreatedAt").AsDateTimeOffset().NotNullable()
                .WithColumn("UpdatedAt").AsDateTimeOffset().NotNullable();

            Create.TableForModel("HygieneDeadStates")
                .WithColumn("DownloadClientId").AsInt32().NotNullable()
                .WithColumn("DownloadId").AsString().Nullable()
                .WithColumn("Strikes").AsInt32().NotNullable()
                .WithColumn("LastObservedAt").AsDateTimeOffset().NotNullable();

            Create.Index().OnTable("HygieneCleanupClients").OnColumn("DownloadClientId").Ascending().WithOptions().Unique();
            Create.Index().OnTable("HygieneDeadStates").OnColumn("DownloadClientId").Ascending().OnColumn("DownloadId").Ascending().WithOptions().Unique();
        }
    }
}
