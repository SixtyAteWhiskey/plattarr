using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using NLog;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Notifications;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneEventService
    {
        bool Record(HygieneEventEntry entry);
        List<HygieneEventEntry> Recent(int before = 0, int limit = 50, bool includeJobs = false);
        List<HygieneEventAggregate> Aggregate(int hours, bool includeDryRun);
    }

    public class HygieneEventService : IHygieneEventService, IHandleAsync<HygieneEventRecorded>, IHandle<ApplicationStartedEvent>
    {
        private readonly IHygieneEventRepository _events;
        private readonly IEventAggregator _bus;
        private readonly INotificationFactory _notifications;
        private readonly INotificationStatusService _notificationStatus;
        private readonly Logger _logger;
        private readonly object _gate = new();
        private DateTime _lastRetention;

        public HygieneEventService(IHygieneEventRepository events, IEventAggregator bus, INotificationFactory notifications, INotificationStatusService notificationStatus, Logger logger)
        {
            _events = events;
            _bus = bus;
            _notifications = notifications;
            _notificationStatus = notificationStatus;
            _logger = logger;
        }

        public bool Record(HygieneEventEntry entry)
        {
            if (!HygieneEventTypes.Labels.ContainsKey(entry.EventType) || string.IsNullOrWhiteSpace(entry.DeduplicationKey) ||
                entry.Reason?.Length > 128 || entry.Count < 0 || entry.Grabbed < 0 || entry.Upgrades < 0)
            {
                throw new ArgumentException("Invalid Hygiene audit event.");
            }

            entry = entry.Snapshot();
            entry.Id = 0;
            try
            {
                lock (_gate)
                {
                    entry.DeduplicationKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entry.EventType + ":" + entry.DeduplicationKey)));
                    var existing = _events.FindKey(entry.DeduplicationKey);
                    if (existing != null)
                    {
                        entry = existing;
                    }
                    else
                    {
                        entry.NotificationStatus = entry.DryRun || _notifications.OnHygieneEnabled(entry.EventType).Count == 0 ? "skipped" : "pending";
                        _events.Insert(entry);
                    }

                    if (DateTime.UtcNow - _lastRetention > TimeSpan.FromDays(1))
                    {
                        _events.DeleteBefore(DateTime.UtcNow.AddDays(-366));
                        _lastRetention = DateTime.UtcNow;
                    }
                }

                if (entry.NotificationStatus == "pending")
                {
                    _bus.PublishEvent(new HygieneEventRecorded { Id = entry.Id });
                }

                return true;
            }
            catch (Exception)
            {
                // Never let notification storage replay or interrupt a completed client action.
                _logger.Warn("Unable to record Hygiene activity. Review database health and local logs.");
                return false;
            }
        }

        public List<HygieneEventEntry> Recent(int before = 0, int limit = 50, bool includeJobs = false) => _events.Recent(Math.Max(0, before), Math.Clamp(limit, 1, 100), includeJobs);

        public List<HygieneEventAggregate> Aggregate(int hours, bool includeDryRun) => _events.Aggregate(DateTime.UtcNow.AddHours(-Math.Clamp(hours, 1, 8760)), includeDryRun);

        public void HandleAsync(HygieneEventRecorded message)
        {
            HygieneEventEntry entry;
            lock (_gate)
            {
                entry = _events.Find(message.Id);
                if (entry == null || entry.NotificationStatus != "pending")
                {
                    return;
                }

                entry.NotificationStatus = "sending";
                _events.SetFields(entry, item => item.NotificationStatus);
            }

            var sent = 0;
            var failed = 0;
            foreach (var provider in _notifications.OnHygieneEnabled(entry.EventType))
            {
                try
                {
                    provider.OnHygiene(HygieneNotificationMessage.From(entry));
                    _notificationStatus.RecordSuccess(provider.Definition.Id);
                    sent++;
                }
                catch (Exception)
                {
                    failed++;
                    _notificationStatus.RecordFailure(provider.Definition.Id);
                    _logger.Warn("Unable to send Hygiene notification for event {0}, provider {1}. Review notification settings.", entry.Id, provider.Definition.Id);
                }
            }

            entry.NotificationStatus = failed > 0 ? "failed" : sent > 0 ? "sent" : "skipped";
            _events.SetFields(entry, item => item.NotificationStatus);
        }

        public void Handle(ApplicationStartedEvent message)
        {
            foreach (var entry in _events.Pending())
            {
                if (entry.NotificationStatus == "sending")
                {
                    // The remote service may have accepted the message before shutdown.
                    entry.NotificationStatus = "ambiguous";
                    _events.SetFields(entry, item => item.NotificationStatus);
                }
                else
                {
                    _bus.PublishEvent(new HygieneEventRecorded { Id = entry.Id });
                }
            }
        }
    }
}
