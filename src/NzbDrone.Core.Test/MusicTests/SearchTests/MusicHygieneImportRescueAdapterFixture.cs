using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Music;
using NzbDrone.Core.Music.History;
using NzbDrone.Core.Music.Hygiene;
using NzbDrone.Core.Music.MediaFiles;
using NzbDrone.Core.Music.MediaFiles.TrackImport;
using NzbDrone.Core.Music.MediaFiles.TrackImport.Manual;
using NzbDrone.Core.Music.Parser.Model;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MusicTests.SearchTests
{
    [TestFixture]
    public class MusicHygieneImportRescueAdapterFixture : CoreTest<MusicHygieneImportRescueAdapter>
    {
        private RemoteAlbum _release;
        private ManualImportItem _file;

        [SetUp]
        public void SetUp()
        {
            _release = new RemoteAlbum { Artist = new Artist { Id = 4 }, Albums = new List<Album> { new() { Id = 5 } } };
            var albumRelease = new AlbumRelease { Id = 6, AlbumId = 5, Album = _release.Albums[0] };
            _file = new ManualImportItem
            {
                Path = "/fixture/track.flac", Artist = _release.Artist, Album = _release.Albums[0],
                Release = albumRelease, Tracks = new List<Track> { new() { Id = 7, AlbumReleaseId = 6, AlbumRelease = albumRelease } },
                Rejections = Array.Empty<ImportRejection>()
            };
            Mocker.GetMock<IManualImportService>().Setup(item => item.GetMediaFiles(null, "fixture", _release.Artist, FilterFilesType.None, false)).Returns(new List<ManualImportItem> { _file });
        }

        [Test]
        public void safe_music_rescue_preserves_native_track_ids_and_does_not_replace_existing_files()
        {
            var candidate = Subject.Prepare(_release, "fixture");
            candidate.TargetIds.Should().Equal(7);
            candidate.Push();
            Mocker.GetMock<IManageCommandQueue>().Verify(
                item => item.Push(
                    It.Is<MusicManualImportCommand>(command => !command.ReplaceExistingFiles && command.Files.Count == 1 && command.Files[0].TrackIds.Contains(7) && command.Files[0].DisableReleaseSwitching),
                    It.IsAny<CommandPriority>(),
                    It.IsAny<CommandTrigger>()),
                Times.Once);
        }

        [TestCase("rejected")]
        [TestCase("foreign-track")]
        [TestCase("unknown-release")]
        [TestCase("additional-file")]
        public void unsafe_native_candidates_cannot_be_rescued(string reason)
        {
            if (reason == "rejected")
            {
                _file.Rejections = new[] { new ImportRejection(ImportRejectionReason.NoTracksMatched, "No match") };
            }
            else if (reason == "foreign-track")
            {
                _file.Tracks[0].AlbumRelease = new AlbumRelease { Id = 99, AlbumId = 99, Album = new Album { Id = 99 } };
            }
            else if (reason == "unknown-release")
            {
                _file.Release = null;
            }
            else
            {
                _file.AdditionalFile = true;
            }

            Subject.Prepare(_release, "fixture").Should().BeNull();
        }

        [Test]
        public void confirmation_requires_new_history_for_every_requested_track()
        {
            var now = DateTime.UtcNow;
            var history = new List<AlbumHistory>
            {
                new() { EventType = AlbumHistoryEventType.TrackFileImported, Date = now.AddSeconds(1), Data = new Dictionary<string, string> { [AlbumHistory.TRACK_ID] = "7" } }
            };
            Mocker.GetMock<IHistoryService>().Setup(item => item.FindByDownloadId("fixture")).Returns(history);
            Subject.ImportConfirmed("fixture", now, new[] { 7, 8 }).Should().BeFalse();
            Subject.ImportConfirmed("fixture", now, new[] { 7 }).Should().BeTrue();
            Subject.ImportConfirmed("fixture", now.AddMinutes(1), new[] { 7 }).Should().BeFalse();
        }
    }
}
