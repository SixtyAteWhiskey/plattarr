using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.CustomFormats;
using NzbDrone.Core.Tv.History;
using NzbDrone.Core.Tv.MediaFiles;
using NzbDrone.Core.Tv.Search;

namespace NzbDrone.Core.Test.TvTests.SearchTests
{
    [TestFixture]
    public class TvHygieneSearchSourceFixture : CoreTest<TvHygieneSearchSource>
    {
        private Series _series;
        private List<Episode> _episodes;
        private HygieneSearchPolicy _policy;

        [SetUp]
        public void Setup()
        {
            _series = new Series
            {
                Id = 1, Title = "Fixture show", Monitored = true, Status = SeriesStatusType.Ended,
                QualityProfile = new QualityProfile { UpgradeAllowed = true, CutoffFormatScore = 20 }
            };
            _episodes = Enumerable.Range(1, 2).Select(id => new Episode
            {
                Id = id, SeriesId = 1, SeasonNumber = 1, EpisodeNumber = id, Monitored = true, AirDateUtc = DateTime.UtcNow.AddDays(-2)
            }).ToList();
            _policy = new HygieneSearchPolicy { Scope = "tv-missing" };
            Mocker.GetMock<ISeriesService>().Setup(service => service.GetAllSeries()).Returns(new List<Series> { _series });
            Mocker.GetMock<IEpisodeService>().Setup(service => service.EpisodesWithoutFiles(It.IsAny<PagingSpec<Episode>>(), true, It.IsAny<HashSet<int>>()))
                .Returns(new PagingSpec<Episode> { Records = _episodes });
            Mocker.GetMock<IEpisodeService>().Setup(service => service.GetEpisodesBySeason(1, It.IsAny<int>())).Returns(_episodes);
            Mocker.GetMock<IEpisodeService>().Setup(service => service.GetEpisodesBySeries(It.IsAny<List<int>>())).Returns(_episodes);
            Mocker.GetMock<IQueueService>().Setup(service => service.GetQueue()).Returns(new List<Queue.Queue>());
            Mocker.GetMock<IHistoryService>().Setup(service => service.Since(It.IsAny<DateTime>(), It.IsAny<EpisodeHistoryEventType>())).Returns(new List<EpisodeHistory>());
            Mocker.GetMock<IConfigService>().SetupGet(config => config.ProactiveTvRecentGrabHours).Returns(24);
        }

        [TestCase("auto", 1)]
        [TestCase("seasons", 1)]
        [TestCase("episodes", 2)]
        public void search_mode_selects_native_season_or_episode_units(string mode, int count)
        {
            _policy.TvSearchMode = mode;
            var candidates = Subject.Candidates(_policy, DateTime.UtcNow);
            candidates.Should().HaveCount(count);
            candidates.All(item => item.Eligible).Should().BeTrue();
            if (count == 1)
            {
                candidates.Single().Key.Should().Be("season:1:1");
                candidates.Single().ItemIds.Should().BeEquivalentTo(new[] { 1, 2 });
            }
        }

        [Test]
        public void recent_grab_of_any_episode_holds_a_whole_season()
        {
            _policy.TvSearchMode = "seasons";
            Mocker.GetMock<IHistoryService>().Setup(service => service.Since(It.IsAny<DateTime>(), EpisodeHistoryEventType.Grabbed))
                .Returns(new List<EpisodeHistory> { new() { ItemId = 2, Date = DateTime.UtcNow } });
            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.Reason.Should().Be("grabbed-recently");
        }

        [Test]
        public void specials_and_airing_anime_stay_individual_even_in_season_mode()
        {
            _policy.TvSearchMode = "seasons";
            _episodes.ForEach(episode => episode.SeasonNumber = 0);
            Subject.Candidates(_policy, DateTime.UtcNow).Should().HaveCount(2).And.OnlyContain(item => item.ContentKind == "Special");
            _episodes.ForEach(episode => episode.SeasonNumber = 1);
            _series.SeriesType = SeriesTypes.Anime;
            _episodes[1].AirDateUtc = DateTime.UtcNow.AddDays(4);
            Subject.Candidates(_policy, DateTime.UtcNow).Should().OnlyContain(item => item.Key.StartsWith("episode:"));
        }

        [Test]
        public void auto_mode_requires_evidence_that_a_season_finished()
        {
            _policy.TvSearchMode = "auto";
            _series.Status = SeriesStatusType.Continuing;
            _series.Seasons = new List<Season> { new() { SeasonNumber = 1 } };
            Subject.Candidates(_policy, DateTime.UtcNow).Should().HaveCount(2);
        }

        [Test]
        public void episode_custom_format_gap_can_select_an_upgrade_after_quality_cutoff()
        {
            _policy.Scope = "tv-upgrades";
            _policy.UseQualityCutoff = false;
            _policy.UseCustomFormatScore = true;
            _episodes[0].EpisodeFileId = 10;
            Mocker.GetMock<IMediaFileService>().Setup(service => service.GetFilesBySeriesIds(It.IsAny<List<int>>()))
                .Returns(new List<EpisodeFile> { new() { Id = 10, SeriesId = 1 } });
            Mocker.GetMock<ITvCustomFormatCalculationService>().Setup(service => service.ParseCustomFormat(It.IsAny<EpisodeFile>(), It.IsAny<Series>()))
                .Returns(new List<CustomFormat>());
            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.CustomFormatGap.Should().Be(20);
        }
    }
}
