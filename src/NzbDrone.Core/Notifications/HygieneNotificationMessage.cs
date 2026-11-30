using System;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Modules;

namespace NzbDrone.Core.Notifications
{
    public class HygieneNotificationMessage
    {
        public int EventId { get; set; }
        public string EventType { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
        public DateTime OccurredAt { get; set; }
        public int Count { get; set; }
        public int Grabbed { get; set; }
        public int Upgrades { get; set; }
        public double? DurationSeconds { get; set; }

        public static HygieneNotificationMessage From(HygieneEventEntry entry)
        {
            var scope = entry.MediaKind == 0 ? "Hygiene" : ((MediaKind)entry.MediaKind).ToString();
            var title = HygieneEventTypes.Labels[entry.EventType];
            var detail = entry.EventType == "SeekerCycleCompleted"
                ? $"{entry.Count} searches; {entry.Grabbed} searches grabbed releases, including {entry.Upgrades} upgrades. Duration: {TimeSpan.FromSeconds(entry.DurationSeconds ?? 0):g}."
                : $"{entry.Count} event(s) recorded. Open Hygiene activity for the outcome and recovery controls.";
            return new HygieneNotificationMessage
            {
                EventId = entry.Id, EventType = entry.EventType, Title = "Plattarr: " + title,
                Message = scope + ": " + title + ". " + detail, OccurredAt = entry.OccurredAt,
                Count = entry.Count, Grabbed = entry.Grabbed, Upgrades = entry.Upgrades, DurationSeconds = entry.DurationSeconds
            };
        }
    }
}
