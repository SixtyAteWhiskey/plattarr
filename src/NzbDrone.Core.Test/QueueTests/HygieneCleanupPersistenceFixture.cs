using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneCleanupPersistenceFixture : DbTest
    {
        [Test]
        public void cursor_history_preserves_access_to_old_quarantine_and_unverified_deletion()
        {
            var repository = Mocker.Resolve<HygieneCleanupActionRepository>();
            var now = DateTime.UtcNow;
            var quarantine = repository.Insert(new HygieneCleanupAction { Operation = "quarantine", Status = "quarantined", CreatedAt = now, UpdatedAt = now });
            var deletion = repository.Insert(new HygieneCleanupAction { Operation = "delete", Status = "completed", SourceDeletionStatus = "unverified", CreatedAt = now, UpdatedAt = now });
            for (var i = 0; i < 205; i++)
            {
                repository.Insert(new HygieneCleanupAction { Operation = "stop", Status = "completed", SourceDeletionStatus = "not-requested", CreatedAt = now, UpdatedAt = now });
            }

            var first = repository.Recent(50, 0, false);
            var second = repository.Recent(50, first.Last().Id, false);
            first.Should().HaveCount(50);
            second.Should().HaveCount(50).And.NotIntersectWith(first);
            repository.Recent(50, 0, true).Select(action => action.Id).Should().Equal(deletion.Id, quarantine.Id);
            repository.Recent(50, deletion.Id, true).Should().ContainSingle().Which.Id.Should().Be(quarantine.Id);
            repository.Pending().Select(action => action.Id).Should().BeEquivalentTo(new[] { quarantine.Id, deletion.Id });
        }
    }
}
