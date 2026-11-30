using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Tv.CustomFormats;
using NzbDrone.Core.Tv.History;
using NzbDrone.Core.Tv.MediaFiles;

namespace NzbDrone.Core.Tv.Search
{
    public class TvHygieneSearchSource : IHygieneSearchSource
    {
        private readonly IEpisodeService _episodes;
        private readonly ISeriesService _series;
        private readonly IEpisodeCutoffService _cutoff;
        private readonly IMediaFileService _files;
        private readonly ITvCustomFormatCalculationService _formats;
        private readonly IConfigService _config;
        private readonly IQueueService _queue;
        private readonly IHistoryService _history;
        private readonly ISearchForReleases _search;
        private readonly IProcessDownloadDecisions _decisions;
        private readonly IProactiveTvSearchActivityRepository _activity;

        public TvHygieneSearchSource(IEpisodeService episodes, ISeriesService series, IEpisodeCutoffService cutoff, IMediaFileService files, ITvCustomFormatCalculationService formats, IConfigService config, IQueueService queue, IHistoryService history, ISearchForReleases search, IProcessDownloadDecisions decisions, IProactiveTvSearchActivityRepository activity)
        {
            _episodes = episodes;
            _series = series;
            _cutoff = cutoff;
            _files = files;
            _formats = formats;
            _config = config;
            _queue = queue;
            _history = history;
            _search = search;
            _decisions = decisions;
            _activity = activity;
        }

        public MediaKind Kind => MediaKind.Tv;

        public List<HygieneSearchCandidate> Candidates(HygieneSearchPolicy policy, DateTime now)
        {
            var missing = policy.Scope == "tv-missing";
            var paging = new PagingSpec<Episode> { Page = 1, PageSize = 1000000, SortDirection = SortDirection.Ascending, SortKey = "Id" };
            var episodes = missing ? _episodes.EpisodesWithoutFiles(paging, true).Records.ToList() :
                policy.UseQualityCutoff ? _cutoff.EpisodesWhereCutoffUnmet(paging).Records.ToList() : new List<Episode>();
            var series = _series.GetAllSeries().ToDictionary(item => item.Id);
            var candidateIds = episodes.Select(item => item.Id).ToHashSet();
            var gaps = new Dictionary<int, double>();
            if (!missing && policy.UseCustomFormatScore)
            {
                var library = _episodes.GetEpisodesBySeries(series.Keys.ToList()).Where(episode => episode.HasFile).ToList();
                var files = _files.GetFilesBySeriesIds(series.Keys.ToList()).ToDictionary(file => file.Id);
                foreach (var episode in library)
                {
                    var parent = series[episode.SeriesId];
                    var profile = parent.QualityProfile?.Value;
                    if (profile?.UpgradeAllowed == true && files.TryGetValue(episode.EpisodeFileId, out var file))
                    {
                        var gap = profile.CutoffFormatScore - profile.CalculateCustomFormatScore(_formats.ParseCustomFormat(file, parent));
                        gaps[episode.Id] = Math.Max(0, gap);
                        if (gap > 0 && candidateIds.Add(episode.Id))
                        {
                            episodes.Add(episode);
                        }
                    }
                }
            }

            var schedule = HygieneSearchSettings.Read(_config, policy.Scope);
            var queued = _queue.GetQueue().Select(item => item.GetRemoteEpisode())
                .Where(remote => remote?.Episodes.Any() == true).SelectMany(remote => remote.Episodes.Select(episode => episode.Id)).ToHashSet();
            var failures = _history.Since(now - DownloadRetryPolicy.FailureWindow, EpisodeHistoryEventType.DownloadFailed);
            var limited = TvProactiveFailurePolicy.LimitedSeries(failures, now);
            var grabs = schedule.RecentGrabHours == 0 ? new List<EpisodeHistory>() :
                _history.Since(now.AddHours(-schedule.RecentGrabHours), EpisodeHistoryEventType.Grabbed);
            var recent = (grabs ?? new List<EpisodeHistory>()).Where(row => row.Date >= now.AddHours(-schedule.RecentGrabHours)).Select(row => row.ItemId).ToHashSet();
            var assessments = TvProactiveSeriesEligibility.Evaluate(episodes, series, queued, limited, now, grabs, schedule.RecentGrabHours, policy.MonitoredOnly, false);
            var candidates = assessments.SelectMany(parent => parent.Episodes.Select(item => new HygieneSearchCandidate
            {
                Key = "episode:" + item.Episode.Id,
                ItemId = item.Episode.Id,
                ItemIds = new List<int> { item.Episode.Id },
                ParentId = parent.Series.Id,
                ParentTitle = parent.Series.Title,
                SeasonNumber = item.Episode.SeasonNumber,
                Title = $"{parent.Series.Title} · S{item.Episode.SeasonNumber:00}E{item.Episode.EpisodeNumber:00} · {item.Episode.Title}",
                ContentKind = item.Episode.SeasonNumber == 0 ? "Special" : parent.Series.SeriesType.ToString(),
                Monitored = parent.Series.Monitored && item.Episode.Monitored,
                Missing = missing,
                Eligible = item.Reason == "eligible",
                Reason = item.Reason,
                Added = parent.Series.Added,
                ReleaseDate = item.Episode.AirDateUtc,
                LastSearchTime = item.Episode.LastSearchTime,
                Tags = parent.Series.Tags,
                CustomFormatGap = gaps.GetValueOrDefault(item.Episode.Id)
            })).ToList();
            return SeasonUnits(candidates, series, policy, queued, recent, now);
        }

        private List<HygieneSearchCandidate> SeasonUnits(List<HygieneSearchCandidate> candidates, Dictionary<int, Series> series, HygieneSearchPolicy policy, HashSet<int> queued, HashSet<int> recent, DateTime now)
        {
            var result = new List<HygieneSearchCandidate>();
            foreach (var group in candidates.GroupBy(item => (item.ParentId, item.SeasonNumber)))
            {
                var parent = series[group.Key.ParentId];
                var units = group.ToList();
                if (group.Key.SeasonNumber == 0 || (policy.TvSearchMode == "episodes" && parent.SeriesType != SeriesTypes.Anime))
                {
                    result.AddRange(units);
                    continue;
                }

                var season = _episodes.GetEpisodesBySeason(parent.Id, group.Key.SeasonNumber.Value);
                var wanted = season.Where(episode => !policy.MonitoredOnly || episode.Monitored).ToList();
                var seasonFinished = parent.Status == SeriesStatusType.Ended ||
                    parent.Seasons?.Any(seasonInfo => seasonInfo.SeasonNumber > group.Key.SeasonNumber) == true ||
                    wanted.Any(episode => string.Equals(episode.FinaleType, "season", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(episode.FinaleType, "series", StringComparison.OrdinalIgnoreCase));
                var finished = seasonFinished && wanted.Count > 0 && wanted.All(episode => episode.AirDateUtc.HasValue && episode.AirDateUtc <= now);
                var animeReady = wanted.Count > 0 && wanted.All(episode => episode.AirDateUtc.HasValue && episode.AirDateUtc <= now.AddHours(24));
                var allNeeded = wanted.All(episode => units.Any(unit => unit.ItemId == episode.Id && HygieneSearchSelection.FilterReason(policy, unit, now) == null));
                var wholeSeason = parent.SeriesType == SeriesTypes.Anime ? animeReady :
                    policy.TvSearchMode == "seasons" || (policy.TvSearchMode == "auto" && finished && allNeeded);
                if (!wholeSeason)
                {
                    result.AddRange(units);
                    continue;
                }

                var eligible = units.Where(item => HygieneSearchSelection.FilterReason(policy, item, now) == null).ToList();
                var reason = wanted.Any(episode => queued.Contains(episode.Id)) ? "in-queue" :
                    wanted.Any(episode => recent.Contains(episode.Id)) ? "grabbed-recently" :
                    eligible.Count == 0 ? HygieneSearchSelection.FilterReason(policy, units[0], now) ?? "not-eligible" : null;
                result.Add(new HygieneSearchCandidate
                {
                    Key = $"season:{parent.Id}:{group.Key.SeasonNumber}",
                    ItemId = eligible.FirstOrDefault()?.ItemId ?? units[0].ItemId,
                    ItemIds = eligible.Select(item => item.ItemId).ToList(),
                    ParentId = parent.Id,
                    ParentTitle = parent.Title,
                    SeasonNumber = group.Key.SeasonNumber,
                    Title = $"{parent.Title} · Season {group.Key.SeasonNumber}",
                    ContentKind = parent.SeriesType.ToString(),
                    Monitored = parent.Monitored && units.Any(item => item.Monitored),
                    Missing = units.Any(item => item.Missing),
                    Eligible = reason == null,
                    Reason = reason,
                    Added = parent.Added,
                    ReleaseDate = eligible.Count > 0 ? eligible.Max(item => item.ReleaseDate) : units.Max(item => item.ReleaseDate),
                    LastSearchTime = units.Any(item => item.LastSearchTime == null) ? null : units.Min(item => item.LastSearchTime),
                    Tags = parent.Tags,
                    CustomFormatGap = units.Max(item => item.CustomFormatGap)
                });
            }

            return result;
        }

        public int Search(HygieneSearchPolicy policy, HygieneSearchCandidate candidate)
        {
            var decisions = candidate.Key.StartsWith("season:", StringComparison.Ordinal)
                ? _search.SeasonSearch(candidate.ParentId, candidate.SeasonNumber.Value, _episodes.GetEpisodes(candidate.ItemIds), policy.MonitoredOnly, false, false).GetAwaiter().GetResult()
                : _search.BoundedEpisodeSearch(_episodes.GetEpisode(candidate.ItemId)).GetAwaiter().GetResult();
            return _decisions.ProcessDecisions(decisions).GetAwaiter().GetResult().Grabbed.Count;
        }

        public void Record(HygieneSearchAttempt run, int total, int eligible)
        {
            if (run.Scope == "tv-missing")
            {
                _activity.Insert(new ProactiveTvSearchActivity
                {
                    StartedAt = run.StartedAt, EndedAt = run.EndedAt ?? run.StartedAt, Outcome = run.Outcome, Reason = run.Reason,
                    SeriesId = run.ParentId > 0 ? run.ParentId : null, SeriesTitle = run.ParentTitle,
                    EpisodeId = run.ItemId > 0 ? run.ItemId : null, MissingEpisodes = total, EligibleEpisodes = eligible, GrabbedCount = run.Grabbed
                });
            }
        }
    }
}
