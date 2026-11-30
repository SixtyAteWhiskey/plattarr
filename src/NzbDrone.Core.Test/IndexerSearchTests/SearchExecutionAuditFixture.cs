using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    [TestFixture]
    public class SearchExecutionAuditFixture
    {
        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        [TestCase(true, true, false)]
        [TestCase(true, false, true)]
        public void outage_or_unexecuted_queries_do_not_start_a_library_search_cooldown(bool succeeded, bool failed, bool expected)
        {
            SearchExecutionAudit.CanRecordSearchTime.Should().BeTrue();
            new SearchExecutionAudit().Observe(() =>
            {
                SearchExecutionAudit.Record(succeeded, failed);
                SearchExecutionAudit.CanRecordSearchTime.Should().Be(expected);
                return 0;
            });
            SearchExecutionAudit.CanRecordSearchTime.Should().BeTrue();
        }

        [Test]
        public void observation_flows_across_parallel_provider_tasks_and_restores_the_outer_scope()
        {
            var audit = new SearchExecutionAudit();
            var outer = audit.Observe(() =>
            {
                SearchExecutionAudit.Record(true, false);
                var inner = audit.Observe(() =>
                {
                    Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => SearchExecutionAudit.Record(true, false)))).GetAwaiter().GetResult();
                    return 2;
                });
                inner.SuccessfulQueries.Should().Be(50);
                inner.Grabbed.Should().Be(2);
                SearchExecutionAudit.Record(false, true);
                return 0;
            });
            outer.SuccessfulQueries.Should().Be(1);
            outer.FailedQueries.Should().Be(1);
        }

        [Test]
        public void thrown_search_clears_the_execution_scope()
        {
            var audit = new SearchExecutionAudit();
            Action failed = () => audit.Observe(() => throw new InvalidOperationException("fixture"));
            failed.Should().Throw<InvalidOperationException>();
            SearchExecutionAudit.Record(true, false);
            audit.Observe(() => 0).SuccessfulQueries.Should().Be(0);
        }
    }
}
