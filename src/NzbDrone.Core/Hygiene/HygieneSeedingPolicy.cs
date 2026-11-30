using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Download;

namespace NzbDrone.Core.Hygiene
{
    public static class HygieneSeedingPolicy
    {
        public static string[] Values(string text)
        {
            return (text ?? "").Split(new[] { '\n', '\r', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static bool CategoryMatches(string scope, string category)
        {
            return Values(scope).Contains(category ?? "", StringComparer.OrdinalIgnoreCase);
        }

        public static bool TrackerMatches(string patterns, IEnumerable<string> trackers)
        {
            var domains = Values(patterns);
            return domains.Length == 0 || trackers.Any(tracker => Uri.TryCreate(tracker, UriKind.Absolute, out var uri) &&
                domains.Any(domain => uri.Host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)));
        }

        public static HygieneSeedingRule Match(IEnumerable<HygieneSeedingRule> rules, int clientId, HygieneTransfer torrent)
        {
            return rules.Where(rule => rule.Enabled && (rule.DownloadClientId == 0 || rule.DownloadClientId == clientId))
                .OrderBy(rule => rule.Priority).ThenBy(rule => rule.Id).FirstOrDefault(rule =>
                    CategoryMatches(rule.Categories, torrent.Category) &&
                    TrackerMatches(rule.TrackerPatterns, torrent.Trackers) &&
                    (Values(rule.TagsAny).Length == 0 || Values(rule.TagsAny).Intersect(torrent.Tags, StringComparer.OrdinalIgnoreCase).Any()) &&
                    Values(rule.TagsAll).All(tag => torrent.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) &&
                    (rule.Privacy == "all" || (torrent.IsPrivate.HasValue && torrent.IsPrivate == (rule.Privacy == "private"))));
        }

        public static string HoldReason(HygieneSeedingRule rule, HygieneTransfer torrent, DateTime now)
        {
            if (!torrent.Completed || torrent.Errored)
            {
                return "The torrent is incomplete or has a client error.";
            }

            if (torrent.IsPrivate == null)
            {
                return "Torrent privacy is unknown.";
            }

            if (torrent.SeedingSeconds == null || torrent.SeedingSeconds < 0)
            {
                return "The client did not supply a valid seeding duration.";
            }

            var hours = torrent.SeedingSeconds.Value / 3600d;
            var ratioReached = rule.MaxRatio >= 0 && torrent.Ratio.HasValue && double.IsFinite(torrent.Ratio.Value) &&
                               torrent.Ratio >= rule.MaxRatio && hours >= rule.MinSeedHours;
            var timeReached = rule.MaxSeedHours >= 0 && hours >= rule.MaxSeedHours;
            if (!ratioReached && !timeReached)
            {
                return "The ratio with minimum seed time, or maximum seed time, has not been reached.";
            }

            if (rule.MinSeeders > 0 && (torrent.Seeders == null || torrent.Seeders < rule.MinSeeders))
            {
                return "The minimum number of other seeders is not confirmed.";
            }

            if (rule.InactiveDays >= 0 && (torrent.LastActivity == null || torrent.LastActivity > now ||
                now - torrent.LastActivity.Value < TimeSpan.FromDays(rule.InactiveDays)))
            {
                return "The required inactive period is not confirmed.";
            }

            if (rule.Action == "stop" && torrent.Stopped)
            {
                return "The torrent is already stopped.";
            }

            return null;
        }

        public static void Validate(HygieneSeedingRule rule)
        {
            if (rule == null || string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Length > 200 || rule.DownloadClientId < 0 ||
                Values(rule.Categories).Length == 0 || rule.Privacy is not ("public" or "private" or "all") ||
                rule.Action is not ("stop" or "delete") || (rule.Action == "stop" && rule.DeleteSourceFiles) ||
                !double.IsFinite(rule.MaxRatio) || rule.MaxRatio < -1 || rule.MaxRatio > 100000 ||
                !double.IsFinite(rule.MinSeedHours) || rule.MinSeedHours < 0 || rule.MinSeedHours > 87600 ||
                !double.IsFinite(rule.MaxSeedHours) || rule.MaxSeedHours < -1 || rule.MaxSeedHours > 87600 ||
                (rule.MaxSeedHours < 0 && rule.MaxRatio < 0) || rule.MinSeeders < 0 || rule.MinSeeders > 1000000 ||
                !double.IsFinite(rule.InactiveDays) || rule.InactiveDays < -1 || rule.InactiveDays > 36500 ||
                Values(rule.TrackerPatterns).Any(domain => Uri.CheckHostName(domain) == UriHostNameType.Unknown))
            {
                throw new ArgumentException("Choose a name, explicit categories, valid thresholds, privacy scope, and stop or delete action.");
            }
        }
    }
}
