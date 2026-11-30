using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Jobs;
using Radarr.Http;
using Radarr.Http.REST;

namespace Radarr.Api.V3.Hygiene
{
    [V3ApiController("hygiene/activity")]
    public class HygieneActivityController : Controller
    {
        private readonly IHygieneEventService _events;
        private readonly IHygieneHealthService _health;
        private readonly ITaskManager _tasks;

        public HygieneActivityController(IHygieneEventService events, IHygieneHealthService health, ITaskManager tasks)
        {
            _events = events;
            _health = health;
            _tasks = tasks;
        }

        [HttpGet]
        public IActionResult Recent(int before = 0, int limit = 50, bool includeJobs = false) => Ok(_events.Recent(before, limit, includeJobs));

        [HttpGet("types")]
        public IActionResult Types() => Ok(HygieneEventTypes.Labels.Select(pair => new { EventType = pair.Key, Label = pair.Value }));

        [HttpGet("stats")]
        public IActionResult Stats(int hours = 168, bool includeDryRun = false)
        {
            if (hours < 1 || hours > 8760)
            {
                throw new BadRequestException("The timeframe must be between 1 and 8760 hours.");
            }

            var rows = _events.Aggregate(hours, includeDryRun);
            long Count(string type) => rows.Where(row => row.EventType == type).Sum(row => row.Events);
            Dictionary<string, long> Reasons(string type) => rows.Where(row => row.EventType == type)
                .GroupBy(row => row.Reason ?? "unspecified").ToDictionary(group => group.Key, group => group.Sum(row => row.Events));
            var strikes = rows.Where(row => row.EventType.EndsWith("Strike", StringComparison.Ordinal)).ToList();
            var schedules = _tasks.GetAll().Where(task => task.TypeName.Contains("Hygiene", StringComparison.Ordinal) ||
                task.TypeName.Contains("Proactive", StringComparison.Ordinal) || task.TypeName.EndsWith("MissingMoviesSearchCommand", StringComparison.Ordinal) ||
                task.TypeName.EndsWith("RefreshDownloadsCommand", StringComparison.Ordinal))
                .Select(task => new { Name = task.TypeName.Split('.').Last().Replace("Command", "", StringComparison.Ordinal), task.Interval, task.LastExecution, NextRunAt = task.Interval > 0 ? (DateTime?)task.LastExecution.AddMinutes(task.Interval) : null });
            return Ok(new
            {
                GeneratedAt = DateTime.UtcNow,
                TimeframeHours = hours,
                IncludeDryRun = includeDryRun,
                RetentionDays = 366,
                Events = new { Total = rows.Sum(row => row.Events), ByType = rows.GroupBy(row => row.EventType).ToDictionary(group => group.Key, group => group.Sum(row => row.Events)) },
                Strikes = new { Total = strikes.Sum(row => row.Events), ByType = strikes.GroupBy(row => row.EventType).ToDictionary(group => group.Key, group => group.Sum(row => row.Events)), Recovered = Count("StrikeReset") },
                Removals = new { Total = Count("QueueItemDeleted"), ByReason = Reasons("QueueItemDeleted") },
                Cleaned = new { Total = Count("DownloadCleaned"), Stopped = Count("DownloadStopped"), ByReason = Reasons("DownloadCleaned") },
                Searches = new { Total = Count("SearchTriggered"), Completed = Count("SearchCompleted"), Failed = Count("SearchFailed"), Grabbed = Count("SearchItemGrabbed"), ReleasesGrabbed = rows.Where(row => row.EventType == "SearchItemGrabbed").Sum(row => row.Grabbed), ByReason = Reasons("SearchTriggered") },
                Cycles = new { Total = Count("SeekerCycleCompleted"), Searches = rows.Where(row => row.EventType == "SeekerCycleCompleted").Sum(row => row.Count), Grabbed = rows.Where(row => row.EventType == "SeekerCycleCompleted").Sum(row => row.Grabbed), Upgrades = rows.Where(row => row.EventType == "SeekerCycleCompleted").Sum(row => row.Upgrades) },
                Jobs = new { Total = Count("JobCompleted") + Count("JobFailed"), Completed = Count("JobCompleted"), Failed = Count("JobFailed"), ByType = rows.Where(row => row.EventType is "JobCompleted" or "JobFailed").GroupBy(row => row.Reason).ToDictionary(group => group.Key, group => new { Total = group.Sum(row => row.Events), Failed = group.Where(row => row.EventType == "JobFailed").Sum(row => row.Events), LastRunAt = group.Max(row => row.LastOccurredAt) }), Schedules = schedules },
                Health = _health.Snapshot()
            });
        }
    }
}
