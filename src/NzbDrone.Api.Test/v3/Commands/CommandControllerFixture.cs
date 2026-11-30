using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Composition;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.SignalR;
using Radarr.Api.V3.Commands;
using Radarr.Http.REST;

namespace NzbDrone.Api.Test.v3.Commands
{
    [TestFixture]
    public class CommandControllerFixture
    {
        [Test]
        public void unknown_command_is_rejected_before_reading_body_or_queueing_work()
        {
            var queue = new Mock<IManageCommandQueue>();
            var controller = new CommandController(queue.Object, new Mock<IBroadcastSignalRMessage>().Object, new KnownTypes(new List<System.Type>()));

            FluentActions.Invoking(() => controller.StartCommand(new CommandResource { Name = "NotACommand" }))
                .Should().Throw<BadRequestException>().WithMessage("*Unknown command name.");

            queue.VerifyNoOtherCalls();
        }
    }
}
