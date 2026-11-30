using System;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneSeedingPolicyFixture
    {
        private static HygieneTransfer Torrent() => new()
        {
            Category = "movies", Completed = true, IsPrivate = false, Ratio = 2,
            SeedingSeconds = 86400, Seeders = 3, LastActivity = DateTime.UtcNow.AddDays(-3),
            Trackers = new[] { "https://announce.example.org/announce" }, Tags = new[] { "ready", "public" }
        };

        [Test]
        public void first_matching_enabled_rule_wins_even_before_its_threshold_is_met()
        {
            var first = new HygieneSeedingRule { Id = 2, Enabled = true, Priority = 1, Categories = "movies", MaxRatio = 50 };
            var second = new HygieneSeedingRule { Id = 1, Enabled = true, Priority = 2, Categories = "movies" };
            HygieneSeedingPolicy.Match(new[] { second, first }, 1, Torrent()).Should().BeSameAs(first);
            HygieneSeedingPolicy.HoldReason(first, Torrent(), DateTime.UtcNow).Should().NotBeNull();
        }

        [Test]
        public void tracker_domains_require_a_hostname_boundary_and_tags_respect_any_and_all()
        {
            var rule = new HygieneSeedingRule { Enabled = true, Categories = "movies", TrackerPatterns = "example.org", TagsAny = "unknown,ready", TagsAll = "public,ready" };
            var torrent = Torrent();
            HygieneSeedingPolicy.Match(new[] { rule }, 1, torrent).Should().BeSameAs(rule);
            torrent.Trackers = new[] { "https://notexample.org/announce" };
            HygieneSeedingPolicy.Match(new[] { rule }, 1, torrent).Should().BeNull();
            torrent = Torrent();
            torrent.Tags = new[] { "ready" };
            HygieneSeedingPolicy.Match(new[] { rule }, 1, torrent).Should().BeNull();
        }

        [Test]
        public void ratio_requires_minimum_seed_time_but_maximum_time_is_an_alternative()
        {
            var rule = new HygieneSeedingRule { MaxRatio = 2, MinSeedHours = 24, MaxSeedHours = 48 };
            var torrent = Torrent();
            torrent.SeedingSeconds = 3600;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().NotBeNull();
            torrent.SeedingSeconds = 48 * 3600;
            torrent.Ratio = null;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().BeNull();
            rule.MinSeeders = 4;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().NotBeNull();
        }

        [Test]
        public void unknown_privacy_duration_seeders_and_activity_fail_closed()
        {
            var rule = new HygieneSeedingRule { MinSeeders = 1, InactiveDays = 2 };
            var torrent = Torrent();
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().BeNull();
            torrent.IsPrivate = null;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().Contain("privacy");
            torrent = Torrent();
            torrent.SeedingSeconds = null;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().Contain("duration");
            torrent = Torrent();
            torrent.Seeders = null;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().Contain("seeders");
            torrent = Torrent();
            torrent.LastActivity = null;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().Contain("inactive");
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void nonfinite_limits_are_rejected(double value)
        {
            var rule = new HygieneSeedingRule { Name = "Rule", Categories = "movies", MaxRatio = value };
            Action validate = () => HygieneSeedingPolicy.Validate(rule);
            validate.Should().Throw<ArgumentException>();
        }

        [Test]
        public void incomplete_error_and_already_stopped_torrents_are_held()
        {
            var rule = new HygieneSeedingRule();
            var torrent = Torrent();
            torrent.Completed = false;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().NotBeNull();
            torrent.Completed = true;
            torrent.Errored = true;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().NotBeNull();
            torrent.Errored = false;
            torrent.Stopped = true;
            HygieneSeedingPolicy.HoldReason(rule, torrent, DateTime.UtcNow).Should().Contain("already stopped");
        }
    }
}
