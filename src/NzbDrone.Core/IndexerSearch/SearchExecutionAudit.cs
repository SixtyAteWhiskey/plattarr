using System;
using System.Threading;

namespace NzbDrone.Core.IndexerSearch
{
    public class SearchExecutionResult
    {
        private int _successfulQueries;
        private int _failedQueries;

        public int Grabbed { get; set; }

        public int SuccessfulQueries
        {
            get => Volatile.Read(ref _successfulQueries);
            set => _successfulQueries = value;
        }

        public int FailedQueries
        {
            get => Volatile.Read(ref _failedQueries);
            set => _failedQueries = value;
        }

        internal void Record(bool succeeded, bool failed)
        {
            if (succeeded)
            {
                Interlocked.Increment(ref _successfulQueries);
            }

            if (failed)
            {
                Interlocked.Increment(ref _failedQueries);
            }
        }
    }

    public interface ISearchExecutionAudit
    {
        SearchExecutionResult Observe(Func<int> search);
    }

    public class SearchExecutionAudit : ISearchExecutionAudit
    {
        private static readonly AsyncLocal<SearchExecutionResult> Current = new();

        // Outside a guarded Hygiene search, native search behavior is unchanged.
        // An outage must not stamp a failed attempt as a completed library search
        // and postpone its next attempt for the minimum cycle duration.
        public static bool CanRecordSearchTime => Current.Value == null ||
            (Current.Value.SuccessfulQueries > 0 && Current.Value.FailedQueries == 0);

        public SearchExecutionResult Observe(Func<int> search)
        {
            var previous = Current.Value;
            var result = new SearchExecutionResult();
            Current.Value = result;
            try
            {
                result.Grabbed = search();
                return result;
            }
            finally
            {
                Current.Value = previous;
            }
        }

        public static void Record(bool succeeded, bool failed)
        {
            Current.Value?.Record(succeeded, failed);
        }
    }
}
