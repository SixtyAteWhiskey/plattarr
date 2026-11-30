using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace NzbDrone.Core.Hygiene
{
    public static class HygieneSearchSelection
    {
        public static readonly string[] Scopes =
        {
            "movies-missing", "movies-upgrades", "tv-missing", "tv-upgrades", "music-missing", "music-upgrades"
        };

        public static readonly string[] Strategies =
        {
            "balanced-weighted", "oldest-search-first", "oldest-search-weighted", "newest-first",
            "newest-weighted", "random", "custom-format-gap-weighted"
        };

        public static HashSet<int> Tags(string value)
        {
            var tags = new HashSet<int>();
            foreach (var tag in HygieneSeedingPolicy.Values(value))
            {
                if (!int.TryParse(tag, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
                {
                    throw new ArgumentException("Tag filters must contain existing numeric tag IDs.");
                }

                tags.Add(id);
            }

            return tags;
        }

        public static void Validate(HygieneSearchPolicy policy)
        {
            if (policy == null || !Scopes.Contains(policy.Scope) || !Strategies.Contains(policy.Strategy) ||
                policy.GraceHours < 0 || policy.GraceHours > 8760 || policy.MinimumCycleHours < 0 || policy.MinimumCycleHours > 8760 ||
                policy.MaxRestDays < 1 || policy.MaxRestDays > 365 || policy.TvSearchMode is not ("episodes" or "seasons" or "auto") ||
                !TimeOnly.TryParseExact(policy.QuietStart, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !TimeOnly.TryParseExact(policy.QuietEnd, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || start == end)
            {
                throw new ArgumentException("Choose a valid scope, selection strategy, search mode, cycle duration, and distinct quiet-hour times.");
            }

            Tags(policy.IncludeTags);
            Tags(policy.SkipTags);
        }

        public static bool QuietHours(HygieneSearchPolicy policy, DateTime utcNow, TimeZoneInfo zone)
        {
            if (!policy.QuietHoursEnabled)
            {
                return false;
            }

            var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone));
            var start = TimeOnly.ParseExact(policy.QuietStart, "HH:mm", CultureInfo.InvariantCulture);
            var end = TimeOnly.ParseExact(policy.QuietEnd, "HH:mm", CultureInfo.InvariantCulture);
            return start < end ? local >= start && local < end : local >= start || local < end;
        }

        public static string FilterReason(HygieneSearchPolicy policy, HygieneSearchCandidate candidate, DateTime now)
        {
            if (policy.MonitoredOnly && !candidate.Monitored)
            {
                return "unmonitored";
            }

            if (!(policy.Scope.StartsWith("movies-", StringComparison.Ordinal) && policy.FollowMovieAvailability) &&
                candidate.ReleaseDate.HasValue && candidate.ReleaseDate.Value.AddHours(policy.GraceHours) > now)
            {
                return "release-grace-period";
            }

            if (Tags(policy.SkipTags).Overlaps(candidate.Tags))
            {
                return "excluded-tag";
            }

            var included = Tags(policy.IncludeTags);
            if (included.Count > 0 && !included.Overlaps(candidate.Tags))
            {
                return "required-tag-missing";
            }

            if (!candidate.Eligible)
            {
                return candidate.Reason ?? "not-eligible";
            }

            return policy.MinimumCycleHours > 0 && candidate.LastSearchTime >= now.AddHours(-policy.MinimumCycleHours)
                ? "searched-recently" : null;
        }

        public static List<HygieneSearchCandidate> Order(IEnumerable<HygieneSearchCandidate> candidates, HygieneSearchPolicy policy, string seed, DateTime now, int limit = 10)
        {
            var remaining = candidates.ToList();
            var result = new List<HygieneSearchCandidate>();
            var grouped = policy.Scope.StartsWith("music-", StringComparison.Ordinal) || policy.Scope.StartsWith("tv-", StringComparison.Ordinal);
            while (remaining.Count > 0 && result.Count < limit)
            {
                HygieneSearchCandidate selected;
                if (grouped)
                {
                    // Draw a series/artist first so a large season or discography cannot monopolize searches.
                    var groups = remaining.GroupBy(candidate => candidate.ParentId).ToDictionary(group => group.Key, group => group.ToList());
                    var parents = groups.Select(group => new HygieneSearchCandidate
                    {
                        Key = "parent:" + group.Key,
                        ParentId = group.Key,
                        Added = group.Value.Max(item => item.Added),
                        LastSearchTime = group.Value.Any(item => item.LastSearchTime == null) ? null : group.Value.Min(item => item.LastSearchTime),
                        Missing = group.Value.Any(item => item.Missing),
                        CustomFormatGap = group.Value.Max(item => item.CustomFormatGap)
                    });
                    var parent = Rank(parents, policy, seed, now).First();
                    var units = groups[parent.ParentId];
                    selected = policy.Strategy == "custom-format-gap-weighted" && policy.UseCustomFormatScore
                        ? units.OrderByDescending(item => item.Missing).ThenByDescending(item => item.CustomFormatGap ?? 0).ThenBy(item => Draw(seed, item.Key)).First()
                        : units.OrderBy(item => Draw(seed, item.Key)).First();
                }
                else
                {
                    selected = Rank(remaining, policy, seed, now).First();
                }

                result.Add(selected);
                remaining.Remove(selected);
            }

            return result;
        }

        private static IOrderedEnumerable<HygieneSearchCandidate> Rank(IEnumerable<HygieneSearchCandidate> candidates, HygieneSearchPolicy policy, string seed, DateTime now)
        {
            return policy.Strategy switch
            {
                "oldest-search-first" => candidates.OrderBy(item => item.LastSearchTime ?? DateTime.MinValue).ThenBy(item => Draw(seed, item.Key)),
                "newest-first" => candidates.OrderByDescending(item => item.Added).ThenBy(item => Draw(seed, item.Key)),
                _ => candidates.OrderBy(item => -Math.Log(Draw(seed, item.Key)) / Weight(item, policy, now)).ThenBy(item => item.Key, StringComparer.Ordinal)
            };
        }

        private static double Weight(HygieneSearchCandidate item, HygieneSearchPolicy policy, DateTime now)
        {
            var sinceSearch = item.LastSearchTime.HasValue ? Math.Clamp((now - item.LastSearchTime.Value).TotalDays, 0, 3650) : 3650;
            var sinceAdded = Math.Max(0, (now - item.Added).TotalDays);
            var balanced = (1 + Math.Sqrt(sinceSearch)) * (1 + (30 / (1 + sinceAdded)));
            return policy.Strategy switch
            {
                "oldest-search-weighted" => 1 + sinceSearch,
                "newest-weighted" => 1 / (1 + sinceAdded),
                "random" => 1,
                "custom-format-gap-weighted" when policy.UseCustomFormatScore =>
                    (1 + (item.Missing ? 10000 : SafeGap(item.CustomFormatGap))) * (1 + Math.Sqrt(sinceSearch)),
                _ => balanced
            };
        }

        private static double SafeGap(double? value) => value.HasValue && double.IsFinite(value.Value) ? Math.Clamp(value.Value, 0, 10000) : 0;

        private static double Draw(string seed, string key)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(seed + ":" + key));
            var value = BinaryPrimitives.ReadUInt64BigEndian(bytes);
            return Math.Clamp((value + 1d) / (ulong.MaxValue + 2d), 0.000000000001, 0.999999999999);
        }
    }
}
