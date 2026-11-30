using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.History;
using NzbDrone.Core.Movies.MediaFiles;
using NzbDrone.Core.Movies.Search;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MovieTests.SearchTests
{
    [TestFixture]
    public class MovieHygieneSearchSourceFixture : CoreTest<MovieHygieneSearchSource>
    {
        private Movie _movie;
        private HygieneSearchPolicy _policy;

        [SetUp]
        public void Setup()
        {
            _policy = new HygieneSearchPolicy { Scope = "movies-upgrades", UseQualityCutoff = false, UseCustomFormatScore = true };
            _movie = new Movie
            {
                Id = 1, MovieFileId = 2, Monitored = true, MinimumAvailability = MovieStatusType.Announced,
                QualityProfile = new QualityProfile { UpgradeAllowed = true, CutoffFormatScore = 20 }
            };
            Mocker.GetMock<IMovieService>().Setup(service => service.GetAllMovies()).Returns(new List<Movie> { _movie });
            Mocker.GetMock<IMediaFileService>().Setup(service => service.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                .Returns(new List<MovieFile> { new() { Id = 2, MovieId = 1 } });
            Mocker.GetMock<ICustomFormatCalculationService>().Setup(service => service.ParseCustomFormat(It.IsAny<MovieFile>(), It.IsAny<Movie>()))
                .Returns(new List<CustomFormat>());
            Mocker.GetMock<IQueueService>().Setup(service => service.GetQueue()).Returns(new List<Queue.Queue>());
            Mocker.GetMock<IHistoryService>().Setup(service => service.Since(It.IsAny<DateTime>(), It.IsAny<MovieHistoryEventType>())).Returns(new List<MovieHistory>());
        }

        [Test]
        public void custom_format_gap_adds_a_file_even_when_quality_cutoff_is_met()
        {
            var item = Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Subject;
            item.Eligible.Should().BeTrue();
            item.CustomFormatGap.Should().Be(20);
            _movie.QualityProfile.CutoffFormatScore = 0;
            Subject.Candidates(_policy, DateTime.UtcNow).Should().BeEmpty();
        }

        [Test]
        public void disabled_profile_upgrades_and_disabled_score_policy_never_add_score_candidates()
        {
            _movie.QualityProfile.UpgradeAllowed = false;
            Subject.Candidates(_policy, DateTime.UtcNow).Should().BeEmpty();
            _policy.UseCustomFormatScore = false;
            Subject.Candidates(_policy, DateTime.UtcNow).Should().BeEmpty();
            Mocker.GetMock<ICustomFormatCalculationService>().Verify(service => service.ParseCustomFormat(It.IsAny<MovieFile>(), It.IsAny<Movie>()), Times.Never());
        }

        [Test]
        public void turning_off_monitoring_filter_does_not_bypass_a_recent_grab()
        {
            _movie.Monitored = false;
            _policy.MonitoredOnly = false;
            Mocker.GetMock<IConfigService>().SetupGet(config => config.ProactiveMovieUpgradeRecentGrabHours).Returns(24);
            Mocker.GetMock<IHistoryService>().Setup(service => service.Since(It.IsAny<DateTime>(), MovieHistoryEventType.Grabbed))
                .Returns(new List<MovieHistory> { new() { ParentId = 1, Date = DateTime.UtcNow } });
            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.Reason.Should().Be("grabbed-recently");
        }
    }
}
