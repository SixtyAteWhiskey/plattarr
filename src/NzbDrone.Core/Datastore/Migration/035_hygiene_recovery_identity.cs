using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(35)]
    public class hygiene_recovery_identity : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("HygieneActions")
                .AddColumn("WithoutContent").AsBoolean().NotNullable().WithDefaultValue(false);
        }
    }
}
