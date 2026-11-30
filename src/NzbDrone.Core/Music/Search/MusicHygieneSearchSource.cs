using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Music.CustomFormats;
using NzbDrone.Core.Music.History;
using NzbDrone.Core.Music.MediaFiles;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.Music.Search
{
    public class MusicHygieneSearchSource : IHygieneSearchSource
    {
        private readonly IAlbumService _albums;
        private readonly IAlbumCutoffService _cutoff;
        private readonly ITrackService _tracks;
        private readonly IMediaFileService _files;
        private readonly IMusicCustomFormatCalculationService _formats;
        private readonly IConfigService _config;
        private readonly IQueueService _queue;
        private readonly IHistoryService _history;
        private readonly ISearchForReleases _search;
        private readonly IProcessDownloadDecisions _decisions;
        private readonly IProactiveMusicSearchActivityRepository _activity;

        public MusicHygieneSearchSource(IAlbumService albums, IAlbumCutoffService cutoff, ITrackService tracks, IMediaFileService files, IMusicCustomFormatCalculationService formats, IConfigService config, IQueueService queue, IHistoryService history, ISearchForReleases search, IProcessDownloadDecisions decisions, IProactiveMusicSearchActivityRepository activity)
        {
            _albums = albums;
            _cutoff = cutoff;
            _tracks = tracks;
            _files = files;
            _formats = formats;
            _config = config;
            _queue = queue;
            _history = history;
            _search = search;
            _decisions = decisions;
            _activity = activity;
        }

        public MediaKind Kind => MediaKind.Music;

        public List<HygieneSearchCandidate> Candidates(HygieneSearchPolicy policy, DateTime now)
        {
            var missing = policy.Scope == "music-missing";
            var paging = new PagingSpec<Album> { Page = 1, PageSize = 1000000, SortDirection = SortDirection.Ascending, SortKey = "Id" };
            var albums = missing ? _albums.AlbumsWithoutFiles(paging).Records.ToList() :
                policy.UseQualityCutoff ? _cutoff.AlbumsWhereCutoffUnmet(paging).Records.ToList() : new List<Album>();
            var candidateIds = albums.Select(item => item.Id).ToHashSet();
            if (missing)
            {
                // The native Wanted query excludes undated releases. Seeker treats
                // undated albums as released, provided a selected release has missing tracks.
                foreach (var album in (_albums.GetAllAlbums() ?? new List<Album>()).Where(item => !item.ReleaseDate.HasValue))
                {
                    if (_tracks.TracksWithoutFiles(album.Id).Count > 0 && candidateIds.Add(album.Id))
                    {
                        albums.Add(album);
                    }
                }
            }

            var gaps = new Dictionary<int, double>();
            if (!missing && policy.UseCustomFormatScore)
            {
                var library = _albums.GetAllAlbums();
                var files = library.Select(album => album.ArtistId).Distinct().SelectMany(id => _files.GetFilesByArtist(id))
                    .GroupBy(file => file.AlbumId).ToDictionary(group => group.Key, group => group.OrderBy(file => file.Id).First());
                foreach (var album in library)
                {
                    var artist = album.Artist?.Value;
                    var profile = artist?.QualityProfile?.Value;
                    if (profile?.UpgradeAllowed == true && files.TryGetValue(album.Id, out var file) && _tracks.TracksWithoutFiles(album.Id).Count == 0)
                    {
                        // The native Music upgrade comparison uses the first track file.
                        var gap = profile.CutoffFormatScore - profile.CalculateCustomFormatScore(_formats.ParseCustomFormat(file, artist));
                        gaps[album.Id] = Math.Max(0, gap);
                        if (gap > 0 && candidateIds.Add(album.Id))
                        {
                            albums.Add(album);
                        }
                    }
                }
            }

            var schedule = HygieneSearchSettings.Read(_config, policy.Scope);
            var queued = _queue.GetQueue().Select(item => item.GetRemoteAlbum())
                .Where(remote => remote?.Albums.Any() == true).SelectMany(remote => remote.Albums.Select(album => album.Id));
            var failures = _history.Since(now - DownloadRetryPolicy.FailureWindow, AlbumHistoryEventType.DownloadFailed);
            var grabs = schedule.RecentGrabHours == 0 ? new List<AlbumHistory>() : _history.Since(now.AddHours(-schedule.RecentGrabHours), AlbumHistoryEventType.Grabbed);
            var assessments = MusicProactiveEligibility.Evaluate(albums, queued, failures, now, grabs, schedule.RecentGrabHours, policy.MonitoredOnly, false, true);
            return assessments.Select(item => new HygieneSearchCandidate
            {
                Key = "album:" + item.Album.Id,
                ItemId = item.Album.Id,
                ParentId = item.Album.ArtistId,
                ParentTitle = item.Album.Artist?.Value?.Name,
                Title = item.Album.Title,
                Monitored = item.Album.Monitored && item.Album.Artist?.Value?.Monitored == true,
                Missing = missing,
                Eligible = item.Eligible,
                Reason = item.Reason,
                Added = item.Album.Added,
                ReleaseDate = item.Album.ReleaseDate,
                LastSearchTime = item.Album.LastSearchTime,
                Tags = item.Album.Artist?.Value?.Tags ?? new HashSet<int>(),
                CustomFormatGap = gaps.GetValueOrDefault(item.Album.Id)
            }).ToList();
        }

        public int Search(HygieneSearchPolicy policy, HygieneSearchCandidate candidate)
        {
            var decisions = _search.AlbumSearch(candidate.ItemId, false, false, false).GetAwaiter().GetResult();
            return _decisions.ProcessDecisions(decisions).GetAwaiter().GetResult().Grabbed.Count;
        }

        public void Record(HygieneSearchAttempt run, int total, int eligible)
        {
            if (run.Scope == "music-missing")
            {
                _activity.Insert(new ProactiveMusicSearchActivity
                {
                    StartedAt = run.StartedAt, EndedAt = run.EndedAt ?? run.StartedAt, Outcome = run.Outcome, Reason = run.Reason,
                    AlbumId = run.ItemId > 0 ? run.ItemId : null, AlbumTitle = run.Title,
                    MissingAlbums = total, EligibleAlbums = eligible, GrabbedCount = run.Grabbed
                });
            }
        }
    }
}
