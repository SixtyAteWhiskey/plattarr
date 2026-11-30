using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Music.History;
using NzbDrone.Core.Music.MediaFiles;
using NzbDrone.Core.Music.MediaFiles.TrackImport;
using NzbDrone.Core.Music.MediaFiles.TrackImport.Manual;
using NzbDrone.Core.Music.Parser.Model;

namespace NzbDrone.Core.Music.Hygiene
{
    public class MusicHygieneImportRescueAdapter : IHygieneImportRescueAdapter
    {
        private readonly IManualImportService _import;
        private readonly IManageCommandQueue _commands;
        private readonly IHistoryService _history;

        public MusicHygieneImportRescueAdapter(IManualImportService import, IManageCommandQueue commands, IHistoryService history)
        {
            _import = import;
            _commands = commands;
            _history = history;
        }

        public MediaKind Kind => MediaKind.Music;

        public HygieneImportRescueCandidate Prepare(RemoteRelease release, string downloadId)
        {
            if (release is not RemoteAlbum album || !HygieneDownloadIdentity.HasContent(album))
            {
                return null;
            }

            var expected = album.Albums.Select(item => item.Id).ToHashSet();
            var files = _import.GetMediaFiles(null, downloadId, album.Artist, FilterFilesType.None, false);
            if (files == null || files.Count == 0 || files.Any(file =>
                    string.IsNullOrWhiteSpace(file.Path) || file.Artist?.Id != album.Artist.Id ||
                    file.Album == null || !expected.Contains(file.Album.Id) || file.Release == null || file.Release.Id <= 0 ||
                    file.Tracks is not { Count: > 0 } || file.Tracks.Any(track => track.Id <= 0 || track.AlbumId != file.Album.Id) ||
                    file.AdditionalFile || file.ReplaceExistingFiles || file.Rejections == null || file.Rejections.Any()))
            {
                return null;
            }

            // Audio has no safe sample rejection to override. Only a newly resolved,
            // fully matched set with zero native rejections can be rescued.
            var command = new MusicManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                ReplaceExistingFiles = false,
                Files = files.Select(file => new ManualImportFile
                {
                    Path = file.Path, ArtistId = album.Artist.Id, AlbumId = file.Album.Id,
                    AlbumReleaseId = file.Release.Id, TrackIds = file.Tracks.Select(track => track.Id).ToList(),
                    DownloadId = downloadId, Quality = file.Quality, ReleaseGroup = file.ReleaseGroup,
                    IndexerFlags = file.IndexerFlags, DisableReleaseSwitching = true
                }).ToList()
            };
            return new HygieneImportRescueCandidate
            {
                TargetIds = files.SelectMany(file => file.Tracks).Select(track => track.Id).Distinct().OrderBy(id => id).ToArray(),
                Fingerprint = HygieneImportRescueCandidate.ComputeFingerprint(command.Files.Select(file =>
                    file.Path + "|" + file.AlbumId + "|" + file.AlbumReleaseId + "|" + string.Join(",", file.TrackIds.OrderBy(id => id)))),
                Push = () => _commands.Push(command)
            };
        }

        public bool ImportConfirmed(string downloadId, DateTime requestedAt, IReadOnlyCollection<int> targetIds)
        {
            var imported = _history.FindByDownloadId(downloadId)
                .Where(item => item.EventType == AlbumHistoryEventType.TrackFileImported && item.Date > requestedAt)
                .Select(item => item.Data.TryGetValue(AlbumHistory.TRACK_ID, out var value) && int.TryParse(value, out var id) ? id : 0)
                .Where(id => id > 0).ToHashSet();
            return targetIds.Count > 0 && targetIds.ToHashSet().IsSubsetOf(imported);
        }
    }
}
