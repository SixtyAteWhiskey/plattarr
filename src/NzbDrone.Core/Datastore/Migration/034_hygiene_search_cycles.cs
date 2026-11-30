using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(34)]
    public class hygiene_search_cycles : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("HygieneSearchAttempts")
                .WithColumn("ParentTitle").AsString().Nullable()
                .WithColumn("Scope").AsString().Nullable()
                .WithColumn("Key").AsString().Nullable()
                .WithColumn("ItemId").AsInt32().NotNullable()
                .WithColumn("ParentId").AsInt32().NotNullable()
                .WithColumn("Title").AsString().Nullable()
                .WithColumn("ContentKind").AsString().Nullable()
                .WithColumn("Outcome").AsString().Nullable()
                .WithColumn("Reason").AsString().Nullable()
                .WithColumn("DryRun").AsBoolean().NotNullable()
                .WithColumn("Grabbed").AsInt32().NotNullable()
                .WithColumn("StartedAt").AsDateTimeOffset().NotNullable()
                .WithColumn("EndedAt").AsDateTimeOffset().Nullable();

            Create.TableForModel("HygieneSearchPolicies")
                .WithColumn("Scope").AsString().Nullable()
                .WithColumn("Strategy").AsString().Nullable()
                .WithColumn("MonitoredOnly").AsBoolean().NotNullable()
                .WithColumn("IncludeTags").AsString().Nullable()
                .WithColumn("SkipTags").AsString().Nullable()
                .WithColumn("GraceHours").AsInt32().NotNullable()
                .WithColumn("FollowMovieAvailability").AsBoolean().NotNullable()
                .WithColumn("MinimumCycleHours").AsInt32().NotNullable()
                .WithColumn("QuietHoursEnabled").AsBoolean().NotNullable()
                .WithColumn("QuietStart").AsString().Nullable()
                .WithColumn("QuietEnd").AsString().Nullable()
                .WithColumn("TvSearchMode").AsString().Nullable()
                .WithColumn("UseQualityCutoff").AsBoolean().NotNullable()
                .WithColumn("UseCustomFormatScore").AsBoolean().NotNullable()
                .WithColumn("IgnoreStruckDownloads").AsBoolean().NotNullable()
                .WithColumn("RestNoGrabItems").AsBoolean().NotNullable()
                .WithColumn("MaxRestDays").AsInt32().NotNullable();

            Create.TableForModel("HygieneSearchCycles")
                .WithColumn("Scope").AsString().Nullable()
                .WithColumn("Number").AsInt32().NotNullable()
                .WithColumn("StartedAt").AsDateTimeOffset().NotNullable()
                .WithColumn("CompletedAt").AsDateTimeOffset().Nullable()
                .WithColumn("PreviousDurationSeconds").AsDouble().Nullable()
                .WithColumn("LastAttemptAt").AsDateTimeOffset().Nullable()
                .WithColumn("Seed").AsString().Nullable();

            Create.TableForModel("HygieneSearchItemStates")
                .WithColumn("Scope").AsString().Nullable()
                .WithColumn("Key").AsString().Nullable()
                .WithColumn("LastCycle").AsInt32().NotNullable()
                .WithColumn("LastAttemptAt").AsDateTimeOffset().NotNullable()
                .WithColumn("Outcome").AsString().Nullable()
                .WithColumn("NoGrabCount").AsInt32().NotNullable()
                .WithColumn("RestUntilCycle").AsInt32().NotNullable()
                .WithColumn("RestUntilAt").AsDateTimeOffset().Nullable()
                .WithColumn("Reservation").AsString().Nullable();

            Create.Index().OnTable("HygieneSearchPolicies").OnColumn("Scope").Ascending().WithOptions().Unique();
            Create.Index().OnTable("HygieneSearchCycles").OnColumn("Scope").Ascending().WithOptions().Unique();
            Create.Index().OnTable("HygieneSearchItemStates").OnColumn("Scope").Ascending().OnColumn("Key").Ascending().WithOptions().Unique();
        }
    }
}
