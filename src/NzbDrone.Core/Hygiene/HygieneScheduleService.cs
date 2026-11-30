using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;
using Quartz;

namespace NzbDrone.Core.Hygiene
{
    public class HygieneScheduleRule
    {
        public string Scope { get; set; }
        public string Mode { get; set; } = "native";
        public int IntervalSeconds { get; set; } = 300;
        public string Cron { get; set; } = "0 0/5 * ? * * *";
    }

    public class HygieneScheduleState : HygieneScheduleRule
    {
        public DateTime LastRunUtc { get; set; }
    }

    public class HygieneScheduleView : HygieneScheduleRule
    {
        public DateTime? NextRunUtc { get; set; }
    }

    public interface IHygieneScheduleService
    {
        bool HasCustomSchedules { get; }
        bool IsCustom(string scope);
        bool TryAcquire(string scope, DateTime now);
        List<HygieneScheduleView> Read();
        void Save(IEnumerable<HygieneScheduleRule> rules, DateTime now);
        void EnqueueDue(DateTime now);
    }

    // Quartz parses calendar expressions; the existing command queue owns execution.
    // Persist a claim before work starts and coalesce missed times into one run.
    public class HygieneScheduleService : IHygieneScheduleService
    {
        public static readonly string[] Scopes = { "queue", "content", "cleanup", "exclusions" };
        private readonly object _gate = new();
        private readonly Dictionary<string, (DateTime Due, DateTime SentAt)> _lastDispatch = new();
        private readonly IConfigService _config;
        private readonly IManageCommandQueue _commands;

        public HygieneScheduleService(IConfigService config, IManageCommandQueue commands)
        {
            _config = config;
            _commands = commands;
        }

        public bool HasCustomSchedules => RecoverableStates().Any(state => state.Mode != "native" && Enabled(state.Scope));

        public bool IsCustom(string scope) => States().Any(state => state.Scope == scope && state.Mode != "native");

        public List<HygieneScheduleView> Read()
        {
            var states = States();
            return Scopes.Select(scope =>
            {
                var state = states.SingleOrDefault(item => item.Scope == scope) ?? new HygieneScheduleState { Scope = scope };
                return new HygieneScheduleView
                {
                    Scope = scope, Mode = state.Mode, IntervalSeconds = state.IntervalSeconds, Cron = state.Cron,
                    NextRunUtc = state.Mode == "native" ? null : Next(state, TimeZoneInfo.Local)
                };
            }).ToList();
        }

        public void Save(IEnumerable<HygieneScheduleRule> rules, DateTime now)
        {
            var input = rules?.ToList();
            if (input == null || input.Count != Scopes.Length || input.Select(rule => rule?.Scope).Distinct().Count() != Scopes.Length)
            {
                throw new ArgumentException("Supply one schedule for each Hygiene job.");
            }

            foreach (var rule in input)
            {
                Validate(rule);
                if (rule.Mode == "cron" && Next(new HygieneScheduleState { Scope = rule.Scope, Mode = "cron", Cron = rule.Cron, LastRunUtc = now }, TimeZoneInfo.Local) == null)
                {
                    throw new ArgumentException("The cron expression has no future execution time.");
                }
            }

            lock (_gate)
            {
                var old = RecoverableStates();
                var updated = input.Select(rule =>
                {
                    var previous = old.SingleOrDefault(item => item.Scope == rule.Scope);
                    var unchanged = previous != null && previous.Mode == rule.Mode && previous.Cron == rule.Cron.Trim() && previous.IntervalSeconds == rule.IntervalSeconds;
                    return new HygieneScheduleState
                    {
                        Scope = rule.Scope, Mode = rule.Mode, IntervalSeconds = rule.IntervalSeconds, Cron = rule.Cron.Trim(),
                        LastRunUtc = unchanged ? previous.LastRunUtc : DateTime.SpecifyKind(now, DateTimeKind.Utc)
                    };
                }).ToList();
                _config.SaveConfigDictionary(new Dictionary<string, object> { [nameof(IConfigService.HygieneSchedules)] = updated.ToJson() });
            }
        }

        public bool TryAcquire(string scope, DateTime now)
        {
            lock (_gate)
            {
                if (!Enabled(scope))
                {
                    return false;
                }

                var states = States();
                var state = states.SingleOrDefault(item => item.Scope == scope);
                if (state == null || state.Mode == "native")
                {
                    return true;
                }

                if (Next(state, TimeZoneInfo.Local) is not { } due || due > now)
                {
                    return false;
                }

                state.LastRunUtc = DateTime.SpecifyKind(now, DateTimeKind.Utc);
                _config.HygieneSchedules = states.ToJson();
                return true;
            }
        }

        public void EnqueueDue(DateTime now)
        {
            var due = RecoverableStates().Where(state => state.Mode != "native" && Enabled(state.Scope) && Next(state, TimeZoneInfo.Local) is { } next && next <= now)
                .Where(state => CanDispatch(state, now)).Select(state => state.Scope).ToHashSet();
            if (due.Contains("queue") || due.Contains("content"))
            {
                // Refresh and import processing finish before QueueService claims
                // queue/content work. A stale cached queue cannot earn a new strike.
                _commands.Push(new RefreshMonitoredDownloadsCommand(), CommandPriority.High, CommandTrigger.Scheduled);
            }

            if (due.Contains("cleanup"))
            {
                _commands.Push(new HygieneCleanupCommand(), CommandPriority.Low, CommandTrigger.Scheduled);
            }

            if (due.Contains("exclusions"))
            {
                _commands.Push(new HygieneBlacklistSyncCommand(), CommandPriority.Low, CommandTrigger.Scheduled);
            }
        }

        private bool CanDispatch(HygieneScheduleState state, DateTime now)
        {
            lock (_gate)
            {
                var due = Next(state, TimeZoneInfo.Local).Value;
                if (_lastDispatch.TryGetValue(state.Scope, out var previous) && previous.Due == due && now - previous.SentAt < TimeSpan.FromSeconds(30))
                {
                    return false;
                }

                // If a refresh fails before producing a processed snapshot, retry
                // its unclaimed time with backoff instead of flooding the queue.
                _lastDispatch[state.Scope] = (due, now);
                return true;
            }
        }

        public static DateTime? Next(HygieneScheduleState state, TimeZoneInfo zone)
        {
            var last = DateTime.SpecifyKind(state.LastRunUtc, DateTimeKind.Utc);
            return state.Mode switch
            {
                "interval" => last.AddSeconds(state.IntervalSeconds),
                "cron" => new CronExpression(state.Cron, "plattarr-" + state.Scope) { TimeZone = zone }.GetNextValidTimeAfter(new DateTimeOffset(last))?.UtcDateTime,
                _ => null
            };
        }

        public static void Validate(HygieneScheduleRule rule)
        {
            if (rule == null || !Scopes.Contains(rule.Scope) || rule.Mode is not ("native" or "interval" or "cron") ||
                rule.IntervalSeconds < 5 || rule.IntervalSeconds > 604800 || rule.Cron == null || rule.Cron.Length > 256 ||
                (rule.Mode == "cron" && !CronExpression.IsValidExpression(rule.Cron, "plattarr-" + rule.Scope)))
            {
                throw new ArgumentException("Choose a supported job, an interval from 5 seconds to 7 days, or a valid Quartz cron expression.");
            }
        }

        private List<HygieneScheduleState> States()
        {
            var states = Json.Deserialize<List<HygieneScheduleState>>(_config.HygieneSchedules ?? "[]");
            if (states == null || states.Count > Scopes.Length || states.Select(state => state?.Scope).Distinct().Count() != states.Count)
            {
                throw new ArgumentException("Stored Hygiene schedules are invalid; review scheduling settings.");
            }

            foreach (var state in states)
            {
                Validate(state);
                if (state.Mode != "native" && state.LastRunUtc == default)
                {
                    throw new ArgumentException("Stored Hygiene schedule timing is invalid; save its settings again.");
                }
            }

            return states;
        }

        private List<HygieneScheduleState> RecoverableStates()
        {
            try
            {
                return States();
            }
            catch (Exception error) when (error is ArgumentException or JsonException)
            {
                // Invalid custom settings must not stop unrelated native tasks.
                // Action handlers still fail closed through IsCustom/TryAcquire;
                // a complete, validated settings save can repair the configuration.
                return new List<HygieneScheduleState>();
            }
        }

        private bool Enabled(string scope) => scope switch
        {
            "content" => _config.HygieneContentInspectionEnabled,
            "cleanup" => _config.HygieneCleanupEnabled,
            "exclusions" => _config.HygieneExcludedFileNamesSyncEnabled,
            _ => true
        };
    }
}
