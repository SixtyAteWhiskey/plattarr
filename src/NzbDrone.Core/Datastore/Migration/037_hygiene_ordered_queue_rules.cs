using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(37)]
    public class hygiene_ordered_queue_rules : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("HygieneRules")
                .AddColumn("Name").AsString().NotNullable().WithDefaultValue(string.Empty)
                .AddColumn("Priority").AsInt32().NotNullable().WithDefaultValue(0)
                .AddColumn("AppliesTo").AsString().NotNullable().WithDefaultValue("all");

            Delete.Index("IX_HygieneRules_Scope").OnTable("HygieneRules");
            Create.Index("IX_HygieneRules_Scope").OnTable("HygieneRules")
                .OnColumn("ReasonCode").Ascending().OnColumn("MediaKind").Ascending()
                .OnColumn("DownloadClientId").Ascending().OnColumn("TorrentPrivacyScope").Ascending();
        }
    }
}
