using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Music;
using NzbDrone.Core.Music.CustomFormats;
using NzbDrone.Core.Music.History;
using NzbDrone.Core.Music.MediaFiles;
using NzbDrone.Core.Music.Profiles;
using NzbDrone.Core.Music.Search;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.SearchTests
{
    [TestFixture]
    public class MusicHygieneSearchSourceFixture : CoreTest<MusicHygieneSearchSource>
    {
        private Album _album;
        private HygieneSearchPolicy _policy;

        [SetUp]
        public void Setup()
        {
            var artist = new Artist { Id = 1, Monitored = true, QualityProfile = new AudioQualityProfile { UpgradeAllowed = true, CutoffFormatScore = 20 } };
            _album = new Album { Id = 5, Artist = artist, Monitored = true, ReleaseDate = DateTime.UtcNow.AddYears(-1) };
            _policy = new HygieneSearchPolicy { Scope = "music-upgrades", UseQualityCutoff = false, UseCustomFormatScore = true };
            Mocker.GetMock<IAlbumService>().Setup(service => service.GetAllAlbums()).Returns(new List<Album> { _album });
            Mocker.GetMock<IMediaFileService>().Setup(service => service.GetFilesByArtist(1))
                .Returns(new List<TrackFile> { new() { Id = 12, AlbumId = 5 }, new() { Id = 10, AlbumId = 5 } });
            Mocker.GetMock<IMusicCustomFormatCalculationService>().Setup(service => service.ParseCustomFormat(It.IsAny<TrackFile>(), It.IsAny<Artist>()))
                .Returns(new List<CustomFormat>());
            Mocker.GetMock<ITrackService>().Setup(service => service.TracksWithoutFiles(5)).Returns(new List<Track>());
            Mocker.GetMock<IQueueService>().Setup(service => service.GetQueue()).Returns(new List<Queue.Queue>());
            Mocker.GetMock<IHistoryService>().Setup(service => service.Since(It.IsAny<DateTime>(), It.IsAny<AlbumHistoryEventType>())).Returns(new List<AlbumHistory>());
        }

        [Test]
        public void score_uses_the_lowest_track_file_id_for_the_album()
        {
            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.CustomFormatGap.Should().Be(20);
            Mocker.GetMock<IMusicCustomFormatCalculationService>().Verify(service => service.ParseCustomFormat(It.Is<TrackFile>(file => file.Id == 10), It.IsAny<Artist>()), Times.Once());
            Mocker.GetMock<IMusicCustomFormatCalculationService>().Verify(service => service.ParseCustomFormat(It.Is<TrackFile>(file => file.Id == 12), It.IsAny<Artist>()), Times.Never());
        }

        [Test]
        public void an_album_with_a_missing_track_has_no_score_upgrade_entry()
        {
            Mocker.GetMock<ITrackService>().Setup(service => service.TracksWithoutFiles(5)).Returns(new List<Track> { new() { Id = 99 } });
            Subject.Candidates(_policy, DateTime.UtcNow).Should().BeEmpty();
            Mocker.GetMock<IMusicCustomFormatCalculationService>().Verify(service => service.ParseCustomFormat(It.IsAny<TrackFile>(), It.IsAny<Artist>()), Times.Never());
        }

        [Test]
        public void artist_monitoring_is_part_of_album_eligibility_and_can_be_explicitly_overridden()
        {
            _album.Artist.Value.Monitored = false;
            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.Eligible.Should().BeFalse();
            _policy.MonitoredOnly = false;
            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.Eligible.Should().BeTrue();
        }

        [Test]
        public void undated_album_with_missing_tracks_is_eligible_for_a_missing_search()
        {
            _album.ReleaseDate = null;
            _policy.Scope = "music-missing";
            Mocker.GetMock<IAlbumService>().Setup(service => service.AlbumsWithoutFiles(It.IsAny<NzbDrone.Core.Datastore.PagingSpec<Album>>()))
                .Returns(new NzbDrone.Core.Datastore.PagingSpec<Album> { Records = new List<Album>() });
            Mocker.GetMock<ITrackService>().Setup(service => service.TracksWithoutFiles(5)).Returns(new List<Track> { new() { Id = 99 } });

            Subject.Candidates(_policy, DateTime.UtcNow).Should().ContainSingle().Which.Eligible.Should().BeTrue();

            Mocker.GetMock<ITrackService>().Setup(service => service.TracksWithoutFiles(5)).Returns(new List<Track>());
            Subject.Candidates(_policy, DateTime.UtcNow).Should().BeEmpty();
        }
    }
}
