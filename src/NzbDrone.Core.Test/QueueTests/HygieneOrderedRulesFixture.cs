using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NLog;
using NUnit.Framework;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Parser.Model;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Parser.Model;
using QueueItem = NzbDrone.Core.Queue.Queue;

namespace NzbDrone.Core.Test.QueueTests
{
    [TestFixture]
    public class HygieneOrderedRulesFixture
    {
        private HygieneRuleService _service;

        [SetUp]
        public void Setup()
        {
            _service = new HygieneRuleService(new Mock<IHygieneRuleRepository>().Object, LogManager.GetCurrentClassLogger());
        }

        [TestCase(0, 1)]
        [TestCase(50, 1)]
        [TestCase(51, 2)]
        [TestCase(100, 2)]
        public void adjacent_ranges_have_one_owner_and_order_is_stable(int complete, int expected)
        {
            var rules = new[]
            {
                new HygieneRule { Id = 2, ReasonCode = "download-stalled", Enabled = true, MinimumCompletionPercent = 50, Priority = 10 },
                new HygieneRule { Id = 1, ReasonCode = "download-stalled", Enabled = true, MaximumCompletionPercent = 50, Priority = 0 }
            };
            Match(rules, new QueueItem { Size = 100, SizeLeft = 100 - complete }).Id.Should().Be(expected);
        }

        [Test]
        public void disabled_range_does_not_shadow_an_enabled_range_in_the_same_scope()
        {
            var rules = new[]
            {
                new HygieneRule { Id = 1, ReasonCode = "download-stalled", Enabled = false },
                new HygieneRule { Id = 2, ReasonCode = "download-stalled", Enabled = true, Priority = 10 }
            };
            Match(rules, new QueueItem()).Id.Should().Be(2);
        }

        [Test]
        public void scoped_out_of_range_policy_holds_instead_of_falling_back_to_global_removal()
        {
            var rules = new[]
            {
                new HygieneRule { Id = 1, ReasonCode = "download-stalled", Enabled = true },
                new HygieneRule { Id = 2, ReasonCode = "download-stalled", Enabled = true, MediaKind = 1, MaximumCompletionPercent = 50 }
            };
            var item = new QueueItem { Size = 100, SizeLeft = 10 };
            var rule = Match(rules, item);
            rule.Id.Should().Be(2);
            HygieneRuleSafeguards.HoldReason(item, rule, "download-stalled").Should().Contain("completion");
        }

        [TestCase(0, "new", true)]
        [TestCase(5, "new", false)]
        [TestCase(0, "upgrade", false)]
        [TestCase(5, "upgrade", true)]
        public void movie_file_identity_controls_new_and_upgrade_scope(int fileId, string appliesTo, bool expected)
        {
            var item = new QueueItem { RemoteRelease = new RemoteMovie { Movie = new Movie { Id = 1, MovieFileId = fileId } } };
            HygieneRuleSafeguards.ApplicabilityMatches(item, new HygieneRule { AppliesTo = appliesTo }).Should().Be(expected);
        }

        [TestCase(0, 0, "new", true)]
        [TestCase(1, 2, "upgrade", true)]
        [TestCase(0, 2, "new", false)]
        [TestCase(0, 2, "upgrade", false)]
        [TestCase(0, 2, "all", true)]
        public void mixed_episode_packs_only_match_all(int firstFile, int secondFile, string appliesTo, bool expected)
        {
            var item = new QueueItem
            {
                RemoteRelease = new RemoteEpisode
                {
                    Episodes = new List<Episode> { new() { Id = 1, EpisodeFileId = firstFile }, new() { Id = 2, EpisodeFileId = secondFile } }
                }
            };
            HygieneRuleSafeguards.ApplicabilityMatches(item, new HygieneRule { AppliesTo = appliesTo }).Should().Be(expected);
        }

        [TestCase("new")]
        [TestCase("upgrade")]
        public void unmatched_downloads_do_not_guess_file_ownership(string appliesTo)
        {
            HygieneRuleSafeguards.ApplicabilityMatches(new QueueItem(), new HygieneRule { AppliesTo = appliesTo }).Should().BeFalse();
        }

        [Test]
        public void first_slow_rule_without_a_speed_or_time_signal_does_not_hide_a_later_matching_rule()
        {
            var rules = new[]
            {
                new HygieneRule { Id = 1, ReasonCode = "download-slow", Enabled = true, MinimumDownloadRateKiBps = 10 },
                new HygieneRule { Id = 2, ReasonCode = "download-slow", Enabled = true, MaximumDownloadHours = 1, Priority = 10 }
            };
            var item = new QueueItem { DownloadRateBytesPerSecond = 1024 * 100, Added = DateTime.UtcNow.AddHours(-2) };
            HygieneRuleSafeguards.MatchForItem(rules, _service, "download-slow", 1, item).Id.Should().Be(2);
        }

        private HygieneRule Match(IEnumerable<HygieneRule> rules, QueueItem item) =>
            HygieneRuleSafeguards.MatchForItem(rules, _service, "download-stalled", 1, item);
    }
}
