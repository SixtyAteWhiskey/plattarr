using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.IndexerSearchTests
{
    public class ReleaseSearchServiceFixture : CoreTest<ReleaseSearchService>
    {
        private Mock<IIndexer> _mockIndexer;

        [SetUp]
        public void SetUp()
        {
            _mockIndexer = Mocker.GetMock<IIndexer>();
            _mockIndexer.SetupGet(s => s.Definition).Returns(new IndexerDefinition { Id = 1 });
            _mockIndexer.SetupGet(s => s.SupportsSearch).Returns(true);

            Mocker.GetMock<IIndexerFactory>()
                .Setup(s => s.Enabled(It.IsAny<bool>()))
                .Returns(new List<IIndexer> { _mockIndexer.Object });
        }

        private List<SearchCriteriaBase> WatchForSearchCriteria()
        {
            var result = new List<SearchCriteriaBase>();

            _mockIndexer.Setup(v => v.Fetch(It.IsAny<MovieSearchCriteria>()))
                .Callback<MovieSearchCriteria>(s => result.Add(s))
                .ReturnsAsync(new IndexerPageableQueryResult());

            _mockIndexer.Setup(v => v.Fetch(It.IsAny<TvSearchCriteria>()))
                .Callback<TvSearchCriteria>(s => result.Add(s))
                .ReturnsAsync(new IndexerPageableQueryResult());

            return result;
        }

        [TestCase(false, 1, 1, 0)]
        [TestCase(true, 1, 0, 1)]
        [TestCase(true, 0, 0, 1)]
        [TestCase(false, 0, 0, 0)]
        public void automatic_search_audit_distinguishes_empty_success_failure_and_no_request(bool failed, int requests, int successful, int failures)
        {
            _mockIndexer.Setup(indexer => indexer.Fetch(It.IsAny<MovieSearchCriteria>())).ReturnsAsync(new IndexerPageableQueryResult
            {
                HasError = failed,
                Queries = Enumerable.Range(0, requests).Select(_ => new IndexerQueryResult()).ToList()
            });
            var observed = new SearchExecutionAudit().Observe(() =>
            {
                Subject.Search(_mockIndexer.Object, new MovieSearchCriteria { Categories = Array.Empty<int>() }).GetAwaiter().GetResult();
                return 0;
            });
            observed.SuccessfulQueries.Should().Be(successful);
            observed.FailedQueries.Should().Be(failures);
        }

        [Test]
        public void a_query_limit_does_not_count_as_a_successful_empty_search()
        {
            Mocker.GetMock<IIndexerLimitService>().Setup(service => service.AtQueryLimit(It.IsAny<IndexerDefinition>())).Returns(true);
            var observed = new SearchExecutionAudit().Observe(() =>
            {
                Subject.Search(_mockIndexer.Object, new MovieSearchCriteria { Categories = Array.Empty<int>() }).GetAwaiter().GetResult();
                return 0;
            });
            observed.SuccessfulQueries.Should().Be(0);
            observed.FailedQueries.Should().Be(1);
            _mockIndexer.Verify(indexer => indexer.Fetch(It.IsAny<MovieSearchCriteria>()), Times.Never());
        }

        [TestCase("tt0183790", "0183790")]
        [TestCase("0183790", "0183790")]
        [TestCase("183790", "0183790")]
        [TestCase("tt10001870", "10001870")]
        [TestCase("10001870", "10001870")]
        public void should_normalize_imdbid_movie_search_criteria(string input, string expected)
        {
            var allCriteria = WatchForSearchCriteria();

            var request = new NewznabRequest
            {
                t = "movie",
                imdbid = input
            };

            Subject.Search(request, new List<int> { 1 }, false);

            var criteria = allCriteria.OfType<MovieSearchCriteria>().ToList();

            criteria.Count.Should().Be(1);
            criteria[0].ImdbId.Should().Be(expected);
        }

        [TestCase("tt0183790", "0183790")]
        [TestCase("0183790", "0183790")]
        [TestCase("183790", "0183790")]
        [TestCase("tt10001870", "10001870")]
        [TestCase("10001870", "10001870")]
        public void should_normalize_imdbid_tv_search_criteria(string input, string expected)
        {
            var allCriteria = WatchForSearchCriteria();

            var request = new NewznabRequest
            {
                t = "tvsearch",
                imdbid = input
            };

            Subject.Search(request, new List<int> { 1 }, false);

            var criteria = allCriteria.OfType<TvSearchCriteria>().ToList();

            criteria.Count.Should().Be(1);
            criteria[0].ImdbId.Should().Be(expected);
        }
    }
}
