using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Tags;
using Radarr.Http;
using Radarr.Http.REST;

namespace Radarr.Api.V3.Hygiene
{
    public class HygieneSearchConfigResource
    {
        public bool Enabled { get; set; }
        public bool DryRun { get; set; }
        public bool RoundRobin { get; set; }
        public string TimeZone { get; set; }
    }

    public class HygieneSearchScopeResource
    {
        public HygieneSearchPolicy Policy { get; set; }
        public HygieneSearchSchedule Schedule { get; set; }
    }

    [V3ApiController("hygiene/search")]
    public class HygieneSearchController : Controller
    {
        private readonly IConfigService _config;
        private readonly IHygieneSearchCycleService _cycles;
        private readonly IHygieneSearchRunner _runner;
        private readonly ITagService _tags;

        public HygieneSearchController(IConfigService config, IHygieneSearchCycleService cycles, IHygieneSearchRunner runner, ITagService tags)
        {
            _config = config;
            _cycles = cycles;
            _runner = runner;
            _tags = tags;
        }

        [HttpGet("config")]
        public Ok<HygieneSearchConfigResource> Config() => TypedResults.Ok(new HygieneSearchConfigResource
        {
            Enabled = _config.HygieneSearchEnabled,
            DryRun = _config.HygieneSearchDryRun,
            RoundRobin = _config.HygieneSearchRoundRobin,
            TimeZone = TimeZoneInfo.Local.Id
        });

        [HttpPut("config")]
        public Ok<HygieneSearchConfigResource> SaveConfig([FromBody] HygieneSearchConfigResource resource)
        {
            if (resource == null)
            {
                throw new BadRequestException("Search settings are required.");
            }

            _config.SaveConfigDictionary(new Dictionary<string, object>
            {
                [nameof(IConfigService.HygieneSearchEnabled)] = resource.Enabled,
                [nameof(IConfigService.HygieneSearchDryRun)] = resource.DryRun,
                [nameof(IConfigService.HygieneSearchRoundRobin)] = resource.RoundRobin
            });
            return Config();
        }

        [HttpGet("{scope}/config")]
        public Ok<HygieneSearchScopeResource> ScopeConfig(string scope) => TypedResults.Ok(ReadScope(scope));

        [HttpPut("{scope}/config")]
        public Ok<HygieneSearchScopeResource> SaveScope(string scope, [FromBody] HygieneSearchScopeResource resource)
        {
            try
            {
                if (resource?.Policy == null || resource.Policy.Scope != scope || resource.Schedule == null)
                {
                    throw new ArgumentException("Matching search policy and schedule are required.");
                }

                HygieneSearchSelection.Validate(resource.Policy);
                if (!NzbDrone.Core.Download.ProactiveSearchPacing.Valid(resource.Schedule.IntervalMinutes, resource.Schedule.ActiveDownloadLimit, resource.Schedule.RecentGrabHours))
                {
                    throw new ArgumentException("Use 5–1440 minutes, 0–100 active downloads, and a 0–168 hour recent-grab window.");
                }

                var tags = _tags.All().Select(tag => tag.Id).ToHashSet();
                if (!HygieneSearchSelection.Tags(resource.Policy.IncludeTags).IsSubsetOf(tags) || !HygieneSearchSelection.Tags(resource.Policy.SkipTags).IsSubsetOf(tags))
                {
                    throw new ArgumentException("Choose existing library tags.");
                }

                _cycles.Save(resource.Policy);
                HygieneSearchSettings.Save(_config, scope, resource.Schedule);
                return ScopeConfig(scope);
            }
            catch (ArgumentException ex)
            {
                throw new BadRequestException(ex.Message);
            }
        }

        [HttpGet("{scope}/preview")]
        public Ok<HygieneSearchCyclePreview> Preview(string scope, bool dryRun = false)
        {
            ReadScope(scope);
            return TypedResults.Ok(_runner.Preview(scope, dryRun));
        }

        [HttpPost("{scope}/reset")]
        public NoContent Reset(string scope, bool dryRun = false)
        {
            try
            {
                _cycles.Reset(scope, DateTime.UtcNow, dryRun);
                return TypedResults.NoContent();
            }
            catch (ArgumentException ex)
            {
                throw new BadRequestException(ex.Message);
            }
        }

        [HttpGet("history")]
        public Ok<List<HygieneSearchAttempt>> History(int before = 0, int limit = 50, string scope = null, string contentKind = null) => TypedResults.Ok(_runner.History(before, limit, scope, contentKind));

        private HygieneSearchScopeResource ReadScope(string scope)
        {
            try
            {
                return new HygieneSearchScopeResource { Policy = _cycles.Policy(scope), Schedule = HygieneSearchSettings.Read(_config, scope) };
            }
            catch (ArgumentException ex)
            {
                throw new BadRequestException(ex.Message);
            }
        }
    }
}
