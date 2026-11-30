using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies.Search;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandQueueManagerFixture : CoreTest<CommandQueueManager>
    {
        [SetUp]
        public void Setup()
        {
            var id = 0;
            var commands = new List<CommandModel>();

            Mocker.GetMock<ICommandRepository>()
                  .Setup(s => s.Insert(It.IsAny<CommandModel>()))
                  .Returns<CommandModel>(c =>
                  {
                      c.Id = id + 1;
                      commands.Add(c);
                      id++;

                      return c;
                  });

            Mocker.GetMock<ICommandRepository>()
                  .Setup(s => s.Get(It.IsAny<int>()))
                  .Returns<int>(c =>
                  {
                      return commands.SingleOrDefault(e => e.Id == c);
                  });
        }

        [Test]
        public void a_replacement_promotes_and_persists_an_existing_search_without_duplicating_it()
        {
            var original = Subject.Push(new MoviesSearchCommand { MovieIds = new List<int> { 42 } });
            var promoted = Subject.Push(new MoviesSearchCommand
            {
                MovieIds = new List<int> { 42 }, IsReplacementSearch = true, ReplacementMediaKind = 1
            });

            promoted.Should().BeSameAs(original);
            promoted.Priority.Should().Be(CommandPriority.High);
            promoted.Body.IsReplacementSearch.Should().BeTrue();
            promoted.Body.ReplacementMediaKind.Should().Be(1);
            Mocker.GetMock<ICommandRepository>().Verify(repository => repository.Insert(It.IsAny<CommandModel>()), Times.Once());
            Mocker.GetMock<ICommandRepository>().Verify(
                repository => repository.SetFields(original, It.Is<Expression<Func<CommandModel, object>>[]>(fields => fields.Length == 2)),
                Times.Once());
        }

        [Test]
        public void should_not_remove_commands_for_five_minutes_after_they_end()
        {
            var command = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());

            // Start the command to mimic CommandQueue's behaviour
            command.StartedAt = DateTime.Now;
            command.Status = CommandStatus.Started;

            Subject.Start(command);
            Subject.Complete(command, "All done");
            Subject.CleanCommands();

            Subject.Get(command.Id).Should().NotBeNull();

            Mocker.GetMock<ICommandRepository>()
                  .Verify(v => v.Get(It.IsAny<int>()), Times.Never());
        }
    }
}
