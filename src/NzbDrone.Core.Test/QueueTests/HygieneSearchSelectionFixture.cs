using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneSearchSelectionFixture
    {
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void invalid_custom_format_metrics_receive_neutral_weight(double invalid)
        {
            var now = DateTime.UtcNow;
            var candidates = Enumerable.Range(1, 20).Select(id => new HygieneSearchCandidate { Key = id.ToString(), Added = now, CustomFormatGap = invalid }).ToList();
            var policy = new HygieneSearchPolicy { Scope = "movies-upgrades", Strategy = "custom-format-gap-weighted", UseCustomFormatScore = true };
            var actual = HygieneSearchSelection.Order(candidates, policy, "fixture", now).Select(item => item.Key).ToList();
            candidates.ForEach(item => item.CustomFormatGap = 0);
            actual.Should().Equal(HygieneSearchSelection.Order(candidates, policy, "fixture", now).Select(item => item.Key));
        }

        [TestCase(22, 59, false)]
        [TestCase(23, 0, true)]
        [TestCase(0, 0, true)]
        [TestCase(6, 59, true)]
        [TestCase(7, 0, false)]
        public void overnight_quiet_hours_include_the_start_and_exclude_the_end(int hour, int minute, bool expected)
        {
            var policy = new HygieneSearchPolicy { QuietHoursEnabled = true };
            HygieneSearchSelection.QuietHours(policy, new DateTime(2026, 1, 5, hour, minute, 0, DateTimeKind.Utc), TimeZoneInfo.Utc).Should().Be(expected);
        }

        [Test]
        public void quiet_hours_use_the_container_timezone()
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone("test-offset", TimeSpan.FromHours(3), "Test", "Test");
            var policy = new HygieneSearchPolicy { QuietHoursEnabled = true };
            HygieneSearchSelection.QuietHours(policy, new DateTime(2026, 1, 5, 20, 0, 0, DateTimeKind.Utc), zone).Should().BeTrue();
        }

        [Test]
        public void skip_tags_override_include_tags_and_release_grace_can_follow_movie_availability()
        {
            var now = DateTime.UtcNow;
            var policy = new HygieneSearchPolicy { Scope = "movies-missing", IncludeTags = "1", SkipTags = "2", GraceHours = 24 };
            var candidate = new HygieneSearchCandidate { Monitored = true, Eligible = true, ReleaseDate = now, Tags = new() { 1, 2 } };
            HygieneSearchSelection.FilterReason(policy, candidate, now).Should().Be("excluded-tag");
            candidate.Tags.Remove(2);
            HygieneSearchSelection.FilterReason(policy, candidate, now).Should().BeNull();
            policy.FollowMovieAvailability = false;
            HygieneSearchSelection.FilterReason(policy, candidate, now).Should().Be("release-grace-period");
        }

        [Test]
        public void deterministic_preview_order_changes_between_cycles_and_never_duplicates_items()
        {
            var now = DateTime.UtcNow;
            var candidates = Enumerable.Range(1, 30).Select(id => new HygieneSearchCandidate { Key = id.ToString(), Added = now, Eligible = true }).ToList();
            var policy = new HygieneSearchPolicy { Scope = "movies-missing", Strategy = "random" };
            var first = HygieneSearchSelection.Order(candidates, policy, "cycle-one", now);
            HygieneSearchSelection.Order(candidates, policy, "cycle-one", now).Should().Equal(first);
            HygieneSearchSelection.Order(candidates, policy, "cycle-two", now).Should().NotEqual(first);
            first.Select(item => item.Key).Distinct().Should().HaveCount(10);
        }

        [Test]
        public void oldest_search_first_prefers_unsearched_items_and_newest_first_prefers_recent_additions()
        {
            var now = DateTime.UtcNow;
            var candidates = new[]
            {
                new HygieneSearchCandidate { Key = "old-unsearched", Added = now.AddYears(-1) },
                new HygieneSearchCandidate { Key = "new-searched", Added = now, LastSearchTime = now.AddDays(-1) }
            };
            var policy = new HygieneSearchPolicy { Scope = "movies-missing" };
            HygieneSearchSelection.Order(candidates, policy, "seed", now).First().Key.Should().Be("old-unsearched");
            policy.Strategy = "newest-first";
            HygieneSearchSelection.Order(candidates, policy, "seed", now).First().Key.Should().Be("new-searched");
        }

        [Test]
        public void custom_format_strategy_uses_missing_units_before_gap_units_within_a_series()
        {
            var now = DateTime.UtcNow;
            var candidates = new[]
            {
                new HygieneSearchCandidate { Key = "upgrade", ParentId = 1, Added = now, CustomFormatGap = 1000 },
                new HygieneSearchCandidate { Key = "missing", ParentId = 1, Added = now, Missing = true }
            };
            var policy = new HygieneSearchPolicy { Scope = "tv-upgrades", Strategy = "custom-format-gap-weighted", UseCustomFormatScore = true };
            HygieneSearchSelection.Order(candidates, policy, "seed", now).First().Key.Should().Be("missing");
        }
    }
}
