using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies.Search;
using NzbDrone.Core.Tv.Search;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class ReplacementSearchQueueFixture
    {
        private static CommandModel Replacement(int id, int kind)
        {
            return new CommandModel
            {
                Id = id,
                Body = new MoviesSearchCommand { MovieIds = new List<int> { id }, IsReplacementSearch = true, ReplacementMediaKind = kind },
                Status = CommandStatus.Queued,
                Priority = CommandPriority.High,
                QueuedAt = DateTime.UtcNow.AddMinutes(id)
            };
        }

        [Test]
        public void replacements_take_priority_and_rotate_between_media_kinds()
        {
            var queue = new CommandQueue();
            var proactive = new CommandModel { Id = 9, Body = new ProactiveTvSearchCommand(), Status = CommandStatus.Queued, QueuedAt = DateTime.MinValue };
            queue.Add(proactive);
            queue.Add(Replacement(1, 1));
            queue.Add(Replacement(2, 1));
            queue.Add(Replacement(3, 2));
            queue.Add(Replacement(4, 3));
            foreach (var expected in new[] { 1, 3, 4, 2, 9 })
            {
                queue.TryGet(out var command).Should().BeTrue();
                command.Id.Should().Be(expected);
                command.Status = CommandStatus.Completed;
            }
        }

        [Test]
        public void an_active_search_serializes_other_automatic_searches_but_not_unrelated_commands()
        {
            var queue = new CommandQueue();
            var running = Replacement(1, 1);
            running.Status = CommandStatus.Started;
            queue.Add(running);
            queue.Add(Replacement(2, 2));
            queue.Add(new CommandModel { Id = 3, Body = new ProactiveTvSearchCommand(), Status = CommandStatus.Queued });
            queue.TryGet(out _).Should().BeFalse();
            queue.Add(new CommandModel { Id = 4, Body = new MoviesSearchCommand(), Status = CommandStatus.Queued });
            queue.TryGet(out var manual).Should().BeTrue();
            manual.Id.Should().Be(4);
        }

        [Test]
        public void manual_missing_movie_search_is_not_reclassified_as_proactive()
        {
            new MissingMoviesSearchCommand { Trigger = CommandTrigger.Manual }.IsProactiveSearch.Should().BeFalse();
            new MissingMoviesSearchCommand { Trigger = CommandTrigger.Scheduled }.IsProactiveSearch.Should().BeTrue();
        }

        [Test]
        public void disabling_search_holds_automatic_commands_without_losing_manual_work()
        {
            var enabled = false;
            var queue = new CommandQueue(() => enabled);
            queue.Add(Replacement(1, 1));
            queue.Add(new CommandModel { Id = 2, Body = new ProactiveTvSearchCommand(), Status = CommandStatus.Queued });
            queue.Add(new CommandModel { Id = 3, Body = new MoviesSearchCommand(), Status = CommandStatus.Queued });
            queue.TryGet(out var manual).Should().BeTrue();
            manual.Id.Should().Be(3);
            manual.Status = CommandStatus.Completed;
            queue.TryGet(out _).Should().BeFalse();
            queue.Find(1).Status.Should().Be(CommandStatus.Queued);
            enabled = true;
            queue.TryGet(out var replacement).Should().BeTrue();
            replacement.Id.Should().Be(1);
        }

        [Test]
        public void due_proactive_commands_rotate_media_kinds_when_enabled()
        {
            var queue = new CommandQueue();
            queue.Add(new CommandModel { Id = 1, Body = new ProactiveTvSearchCommand(), Status = CommandStatus.Queued });
            queue.Add(new CommandModel { Id = 2, Body = new ProactiveTvUpgradeCommand(), Status = CommandStatus.Queued });
            queue.Add(new CommandModel { Id = 3, Body = new ProactiveMovieUpgradeCommand(), Status = CommandStatus.Queued });
            foreach (var id in new[] { 1, 3, 2 })
            {
                queue.TryGet(out var command).Should().BeTrue();
                command.Id.Should().Be(id);
                command.Status = CommandStatus.Completed;
            }
        }

        [Test]
        public void a_slow_connectivity_probe_does_not_lock_queue_reads_or_writes()
        {
            using var checking = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var queue = new CommandQueue(() =>
            {
                checking.Set();
                release.Wait(TimeSpan.FromSeconds(10));
                return false;
            });
            queue.Add(Replacement(1, 1));
            var consumer = Task.Run(() => queue.TryGet(out _));
            try
            {
                checking.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
                Task.Run(() =>
                {
                    queue.All().Should().HaveCount(1);
                    queue.Add(Replacement(2, 2));
                    queue.PulseAllConsumers();
                }).Wait(TimeSpan.FromSeconds(2)).Should().BeTrue();
            }
            finally
            {
                release.Set();
                consumer.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
            }
        }

        [Test]
        public void empty_optional_fields_do_not_merge_searches_for_different_items()
        {
            var first = new OptionalSearchCommand { ItemIds = new[] { 1 } };
            var second = new OptionalSearchCommand { ItemIds = new[] { 2 } };
            CommandEqualityComparer.Instance.Equals(first, second).Should().BeFalse();
        }

        private class OptionalSearchCommand : Command
        {
            public string OptionalScope { get; set; }
            public int[] ItemIds { get; set; }
        }
    }
}
