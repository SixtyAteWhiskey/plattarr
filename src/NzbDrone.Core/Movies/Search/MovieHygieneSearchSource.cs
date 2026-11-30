using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Movies.History;
using NzbDrone.Core.Movies.MediaFiles;
using NzbDrone.Core.Queue;

namespace NzbDrone.Core.Movies.Search
{
    public class MovieHygieneSearchSource : IHygieneSearchSource
    {
        private readonly IMovieService _movies;
        private readonly IMovieCutoffService _cutoff;
        private readonly IMediaFileService _files;
        private readonly ICustomFormatCalculationService _formats;
        private readonly IConfigService _config;
        private readonly IQueueService _queue;
        private readonly IHistoryService _history;
        private readonly ISearchForReleases _search;
        private readonly IProcessDownloadDecisions _decisions;
        private readonly IProactiveMovieSearchActivityRepository _missingActivity;
        private readonly IProactiveMovieUpgradeActivityRepository _upgradeActivity;

        public MovieHygieneSearchSource(IMovieService movies, IMovieCutoffService cutoff, IMediaFileService files, ICustomFormatCalculationService formats, IConfigService config, IQueueService queue, IHistoryService history, ISearchForReleases search, IProcessDownloadDecisions decisions, IProactiveMovieSearchActivityRepository missingActivity, IProactiveMovieUpgradeActivityRepository upgradeActivity)
        {
            _movies = movies;
            _cutoff = cutoff;
            _files = files;
            _formats = formats;
            _config = config;
            _queue = queue;
            _history = history;
            _search = search;
            _decisions = decisions;
            _missingActivity = missingActivity;
            _upgradeActivity = upgradeActivity;
        }

        public MediaKind Kind => MediaKind.Movies;

        public List<HygieneSearchCandidate> Candidates(HygieneSearchPolicy policy, DateTime now)
        {
            var missing = policy.Scope == "movies-missing";
            var paging = new PagingSpec<Movie> { Page = 1, PageSize = 1000000, SortDirection = SortDirection.Ascending, SortKey = "Id" };
            var movies = missing ? _movies.MoviesWithoutFiles(paging).Records.ToList() :
                policy.UseQualityCutoff ? _cutoff.MoviesWhereCutoffUnmet(paging).Records.ToList() : new List<Movie>();
            var candidateIds = movies.Select(item => item.Id).ToHashSet();
            var gaps = new Dictionary<int, double>();
            if (!missing && policy.UseCustomFormatScore)
            {
                var library = _movies.GetAllMovies().Where(movie => movie.HasFile).ToList();
                var files = _files.GetFilesByMovies(library.Select(movie => movie.Id)).ToDictionary(file => file.Id);
                foreach (var movie in library)
                {
                    if (movie.QualityProfile?.UpgradeAllowed == true && files.TryGetValue(movie.MovieFileId, out var file))
                    {
                        var gap = movie.QualityProfile.CutoffFormatScore - movie.QualityProfile.CalculateCustomFormatScore(_formats.ParseCustomFormat(file, movie));
                        gaps[movie.Id] = Math.Max(0, gap);
                        if (gap > 0 && candidateIds.Add(movie.Id))
                        {
                            movies.Add(movie);
                        }
                    }
                }
            }

            var schedule = HygieneSearchSettings.Read(_config, policy.Scope);
            var queued = _queue.GetQueue().Where(item => item.GetMovie() != null).Select(item => item.GetMovie().Id);
            var failures = _history.Since(now - MovieSearchSafety.FailureWindow, MovieHistoryEventType.DownloadFailed);
            var grabs = schedule.RecentGrabHours == 0 ? new List<MovieHistory>() : _history.Since(now.AddHours(-schedule.RecentGrabHours), MovieHistoryEventType.Grabbed);
            var assessments = MovieProactiveEligibility.Evaluate(movies, queued, failures, now, grabs, schedule.RecentGrabHours, policy.MonitoredOnly, false, policy.FollowMovieAvailability);
            return assessments.Select(item =>
            {
                var movie = item.Movie;
                var metadata = movie.MovieMetadata.Value;
                var release = metadata.DigitalRelease ?? metadata.PhysicalRelease ?? metadata.InCinemas;
                var released = policy.FollowMovieAvailability ? movie.IsAvailable(_config.AvailabilityDelay) :
                    metadata.Status == MovieStatusType.Released && release.HasValue && release <= now;
                return new HygieneSearchCandidate
                {
                    Key = "movie:" + movie.Id,
                    ItemId = movie.Id,
                    ParentId = movie.Id,
                    Title = movie.Title,
                    Monitored = movie.Monitored,
                    Missing = missing,
                    Eligible = released && item.Eligible,
                    Reason = released ? item.Reason : "unavailable",
                    Added = movie.Added,
                    ReleaseDate = release,
                    LastSearchTime = movie.LastSearchTime,
                    Tags = movie.Tags,
                    CustomFormatGap = gaps.GetValueOrDefault(movie.Id)
                };
            }).ToList();
        }

        public int Search(HygieneSearchPolicy policy, HygieneSearchCandidate candidate)
        {
            var decisions = _search.MovieSearch(candidate.ItemId, false, false).GetAwaiter().GetResult();
            return _decisions.ProcessDecisions(decisions).GetAwaiter().GetResult().Grabbed.Count;
        }

        public void Record(HygieneSearchAttempt run, int total, int eligible)
        {
            if (run.Scope == "movies-upgrades")
            {
                _upgradeActivity.Insert(new ProactiveMovieUpgradeActivity
                {
                    StartedAt = run.StartedAt, EndedAt = run.EndedAt ?? run.StartedAt, Outcome = run.Outcome, Reason = run.Reason,
                    MovieId = run.ItemId > 0 ? run.ItemId : null, MovieTitle = run.Title,
                    CutoffUnmetMovies = total, EligibleMovies = eligible, GrabbedCount = run.Grabbed
                });
            }
            else
            {
                _missingActivity.Insert(new ProactiveMovieSearchActivity
                {
                    StartedAt = run.StartedAt, EndedAt = run.EndedAt ?? run.StartedAt, Outcome = run.Outcome, Reason = run.Reason,
                    MovieId = run.ItemId > 0 ? run.ItemId : null, MovieTitle = run.Title,
                    MissingMovies = total, EligibleMovies = eligible, GrabbedCount = run.Grabbed
                });
            }
        }
    }
}
