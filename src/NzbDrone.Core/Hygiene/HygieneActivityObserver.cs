using System;
using NzbDrone.Common.Messaging;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneQueueRunEvent : IEvent
    {
        public DateTime FinishedAt { get; init; } = DateTime.UtcNow;
        public bool Failed { get; init; }
    }

    public class CommandStartedEvent : IEvent
    {
        public CommandModel Command { get; init; }
    }

    public class HygieneActivityObserver : IHandle<CommandStartedEvent>, IHandleAsync<CommandExecutedEvent>,
        IHandle<HygieneSearchCycleCompletedEvent>, IHandle<HygieneQueueRunEvent>
    {
        private readonly IHygieneEventService _activity;

        public HygieneActivityObserver(IHygieneEventService activity)
        {
            _activity = activity;
        }

        public void Handle(CommandStartedEvent message)
        {
            var command = message.Command;
            if (command.Body?.IsReplacementSearch == true)
            {
                _activity.Record(new HygieneEventEntry
                {
                    DeduplicationKey = $"replacement:{command.Id}", EventType = "SearchTriggered", Reason = "replacement",
                    MediaKind = command.Body.ReplacementMediaKind, ReferenceId = command.Id,
                    OccurredAt = command.StartedAt ?? command.QueuedAt
                });
            }
        }

        public void HandleAsync(CommandExecutedEvent message)
        {
            var command = message.Command;
            var complete = command.Status == CommandStatus.Completed;
            if (command.Body?.IsReplacementSearch == true)
            {
                Handle(new CommandStartedEvent { Command = command });
                _activity.Record(new HygieneEventEntry
                {
                    DeduplicationKey = $"replacement-result:{command.Id}", EventType = complete ? "SearchCompleted" : "SearchFailed",
                    Reason = "replacement", MediaKind = command.Body.ReplacementMediaKind, ReferenceId = command.Id
                });
                if (complete && command.Body.GrabbedCount > 0)
                {
                    _activity.Record(new HygieneEventEntry
                    {
                        DeduplicationKey = $"replacement-grab:{command.Id}", EventType = "SearchItemGrabbed", Reason = "replacement",
                        MediaKind = command.Body.ReplacementMediaKind, ReferenceId = command.Id,
                        Count = command.Body.GrabbedCount.Value, Grabbed = command.Body.GrabbedCount.Value
                    });
                }
            }

            if (command.Name is "HygieneCleanup" or "HygieneBlacklistSync" || command.Body?.IsProactiveSearch == true)
            {
                _activity.Record(new HygieneEventEntry
                {
                    DeduplicationKey = $"job:{command.Id}", EventType = complete ? "JobCompleted" : "JobFailed",
                    ReferenceId = command.Id, Reason = command.Name, DurationSeconds = command.Duration?.TotalSeconds
                });
            }
        }

        public void Handle(HygieneSearchCycleCompletedEvent message)
        {
            _activity.Record(new HygieneEventEntry
            {
                DeduplicationKey = $"cycle:{message.Scope}:{message.Cycle}:{message.DryRun}", EventType = "SeekerCycleCompleted",
                MediaKind = (int)HygieneSearchSettings.Kind(message.Scope), Reason = message.Scope, ReferenceId = message.Cycle,
                Count = message.Searched, Grabbed = message.Grabbed, Upgrades = message.Upgrades,
                DryRun = message.DryRun, DurationSeconds = message.DurationSeconds
            });
        }

        public void Handle(HygieneQueueRunEvent message)
        {
            _activity.Record(new HygieneEventEntry
            {
                DeduplicationKey = $"queue-run:{message.FinishedAt:O}", EventType = message.Failed ? "JobFailed" : "JobCompleted",
                Reason = "queue-and-content", OccurredAt = message.FinishedAt
            });
        }
    }
}
