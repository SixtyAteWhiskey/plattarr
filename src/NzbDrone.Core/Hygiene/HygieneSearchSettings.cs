using System;
using System.Collections.Generic;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Hygiene
{
    public static class HygieneSearchSettings
    {
        public static MediaKind Kind(string scope) => scope switch
        {
            "movies-missing" or "movies-upgrades" => MediaKind.Movies,
            "tv-missing" or "tv-upgrades" => MediaKind.Tv,
            "music-missing" or "music-upgrades" => MediaKind.Music,
            _ => throw new ArgumentException("Unknown search scope.")
        };

        public static HygieneSearchSchedule Read(IConfigService config, string scope) => scope switch
        {
            "movies-missing" => Schedule(config.ProactiveMovieSearchEnabled, config.ProactiveMovieSearchIntervalMinutes, config.ProactiveMovieActiveDownloadLimit, config.ProactiveMovieRecentGrabHours),
            "movies-upgrades" => Schedule(config.ProactiveMovieUpgradeEnabled, config.ProactiveMovieUpgradeIntervalMinutes, config.ProactiveMovieUpgradeActiveDownloadLimit, config.ProactiveMovieUpgradeRecentGrabHours),
            "tv-missing" => Schedule(config.ProactiveTvSearchEnabled, config.ProactiveTvSearchIntervalMinutes, config.ProactiveTvActiveDownloadLimit, config.ProactiveTvRecentGrabHours),
            "tv-upgrades" => Schedule(config.ProactiveTvUpgradeEnabled, config.ProactiveTvUpgradeIntervalMinutes, config.ProactiveTvUpgradeActiveDownloadLimit, config.ProactiveTvUpgradeRecentGrabHours),
            "music-missing" => Schedule(config.ProactiveMusicSearchEnabled, config.ProactiveMusicSearchIntervalMinutes, config.ProactiveMusicActiveDownloadLimit, config.ProactiveMusicRecentGrabHours),
            "music-upgrades" => Schedule(config.ProactiveMusicUpgradeEnabled, config.ProactiveMusicUpgradeIntervalMinutes, config.ProactiveMusicUpgradeActiveDownloadLimit, config.ProactiveMusicUpgradeRecentGrabHours),
            _ => throw new ArgumentException("Unknown search scope.")
        };

        public static void Save(IConfigService config, string scope, HygieneSearchSchedule schedule)
        {
            if (schedule == null || !ProactiveSearchPacing.Valid(schedule.IntervalMinutes, schedule.ActiveDownloadLimit, schedule.RecentGrabHours))
            {
                throw new ArgumentException("Use 5–1440 minutes, 0–100 active downloads, and a 0–168 hour recent-grab window. Zero disables either limit.");
            }

            var prefix = scope switch
            {
                "movies-missing" => "ProactiveMovie",
                "movies-upgrades" => "ProactiveMovieUpgrade",
                "tv-missing" => "ProactiveTv",
                "tv-upgrades" => "ProactiveTvUpgrade",
                "music-missing" => "ProactiveMusic",
                "music-upgrades" => "ProactiveMusicUpgrade",
                _ => throw new ArgumentException("Unknown search scope.")
            };
            var search = scope.EndsWith("-missing", StringComparison.Ordinal) ? "Search" : string.Empty;
            config.SaveConfigDictionary(new Dictionary<string, object>
            {
                [prefix + search + "Enabled"] = schedule.Enabled,
                [prefix + search + "IntervalMinutes"] = schedule.IntervalMinutes,
                [prefix + "ActiveDownloadLimit"] = schedule.ActiveDownloadLimit,
                [prefix + "RecentGrabHours"] = schedule.RecentGrabHours
            });
        }

        private static HygieneSearchSchedule Schedule(bool enabled, int interval, int limit, int window) => new()
        {
            Enabled = enabled, IntervalMinutes = interval, ActiveDownloadLimit = limit, RecentGrabHours = window
        };
    }
}
