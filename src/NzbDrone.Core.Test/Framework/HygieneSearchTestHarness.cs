using System;
using System.Collections.Generic;
using Moq;
using NLog;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Modules;
using NzbDrone.Core.Queue;
using NzbDrone.Test.Common.AutoMoq;

namespace NzbDrone.Core.Test.Framework
{
    public class HygieneSearchTestHarness
    {
        public List<HygieneSearchPolicy> Policies { get; } = new();
        public List<HygieneSearchCycle> Cycles { get; } = new();
        public List<HygieneSearchItemState> States { get; } = new();
        public List<HygieneSearchAttempt> Attempts { get; } = new();
        public Mock<IHygieneSearchPolicyRepository> PolicyRepository { get; } = new();
        public Mock<IHygieneSearchCycleRepository> CycleRepository { get; } = new();
        public Mock<IHygieneSearchItemStateRepository> StateRepository { get; } = new();
        public Mock<IHygieneSearchAttemptRepository> AttemptRepository { get; } = new();
        public Mock<IEventAggregator> Events { get; } = new();
        public HygieneSearchCycleService Service { get; }

        public HygieneSearchTestHarness()
        {
            PolicyRepository.Setup(repo => repo.All()).Returns(Policies);
            PolicyRepository.Setup(repo => repo.Insert(It.IsAny<HygieneSearchPolicy>())).Returns<HygieneSearchPolicy>(item =>
            {
                item.Id = Policies.Count + 1;
                Policies.Add(item);
                return item;
            });
            PolicyRepository.Setup(repo => repo.Update(It.IsAny<HygieneSearchPolicy>())).Returns<HygieneSearchPolicy>(item => item);
            CycleRepository.Setup(repo => repo.All()).Returns(Cycles);
            CycleRepository.Setup(repo => repo.Insert(It.IsAny<HygieneSearchCycle>())).Returns<HygieneSearchCycle>(item =>
            {
                item.Id = Cycles.Count + 1;
                Cycles.Add(item);
                return item;
            });
            CycleRepository.Setup(repo => repo.Update(It.IsAny<HygieneSearchCycle>())).Returns<HygieneSearchCycle>(item => item);
            StateRepository.Setup(repo => repo.All()).Returns(States);
            StateRepository.Setup(repo => repo.Insert(It.IsAny<HygieneSearchItemState>())).Returns<HygieneSearchItemState>(item =>
            {
                item.Id = States.Count + 1;
                States.Add(item);
                return item;
            });
            StateRepository.Setup(repo => repo.Update(It.IsAny<HygieneSearchItemState>())).Returns<HygieneSearchItemState>(item => item);
            AttemptRepository.Setup(repo => repo.All()).Returns(Attempts);
            AttemptRepository.Setup(repo => repo.Insert(It.IsAny<HygieneSearchAttempt>())).Returns<HygieneSearchAttempt>(item =>
            {
                item.Id = Attempts.Count + 1;
                Attempts.Add(item);
                return item;
            });
            AttemptRepository.Setup(repo => repo.Update(It.IsAny<HygieneSearchAttempt>())).Returns<HygieneSearchAttempt>(item => item);
            Service = new HygieneSearchCycleService(PolicyRepository.Object, CycleRepository.Object, StateRepository.Object, Events.Object);
        }

        public HygieneSearchRunner Runner(IHygieneSearchSource source, IConfigService config, IQueueService queue)
        {
            Mock.Get(config).SetupGet(item => item.HygieneSearchEnabled).Returns(true);
            var commands = new Mock<IManageCommandQueue>();
            commands.Setup(item => item.All()).Returns(new List<CommandModel>());
            var audit = new Mock<ISearchExecutionAudit>();
            audit.Setup(item => item.Observe(It.IsAny<Func<int>>())).Returns<Func<int>>(search => new SearchExecutionResult { Grabbed = search(), SuccessfulQueries = 1 });
            return new HygieneSearchRunner(config, Service, new Mock<IHygieneConnectivityService>().Object, AttemptRepository.Object, queue, commands.Object, new[] { source }, audit.Object, new Mock<IHygieneEventService>().Object, LogManager.GetCurrentClassLogger());
        }

        public static void Use<TSource>(AutoMoqer mocker)
            where TSource : class, IHygieneSearchSource
        {
            var harness = new HygieneSearchTestHarness();
            mocker.SetConstant<IHygieneSearchRunner>(harness.Runner(mocker.Resolve<TSource>(), mocker.GetMock<IConfigService>().Object, mocker.GetMock<IQueueService>().Object));
        }
    }
}
