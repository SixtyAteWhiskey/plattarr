using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Hygiene;
using Radarr.Http;
using Radarr.Http.REST;

namespace Radarr.Api.V3.Hygiene
{
    public class HygieneSafetyResource
    {
        public bool ConnectivityCheckEnabled { get; set; }
        public string ConnectivityCheckUrl { get; set; }
        public bool ResumeErroredEnabled { get; set; }
        public bool ProcessUnmappedQueueEnabled { get; set; }
        public bool ImportRescuePrivateEnabled { get; set; }
        public bool ConnectivityUnavailable { get; set; }
    }

    [V3ApiController("hygiene/safety")]
    public class HygieneSafetyController : Controller
    {
        private readonly IConfigService _config;
        private readonly IHygieneConnectivityService _connectivity;

        public HygieneSafetyController(IConfigService config, IHygieneConnectivityService connectivity)
        {
            _config = config;
            _connectivity = connectivity;
        }

        [HttpGet]
        public Ok<HygieneSafetyResource> Get()
        {
            return TypedResults.Ok(new HygieneSafetyResource
            {
                ConnectivityCheckEnabled = _config.HygieneConnectivityCheckEnabled,
                ConnectivityCheckUrl = _config.HygieneConnectivityCheckUrl,
                ResumeErroredEnabled = _config.HygieneResumeErroredEnabled,
                ProcessUnmappedQueueEnabled = _config.HygieneProcessUnmappedQueueEnabled,
                ImportRescuePrivateEnabled = _config.HygieneImportRescuePrivateEnabled,
                ConnectivityUnavailable = _connectivity.IsUnavailable()
            });
        }

        [HttpPut]
        public Ok<HygieneSafetyResource> Update([FromBody] HygieneSafetyResource resource)
        {
            if (resource == null)
            {
                throw new BadRequestException("Safety settings are required.");
            }

            try
            {
                HygieneConnectivityService.Validate(resource.ConnectivityCheckUrl);
            }
            catch (ArgumentException ex)
            {
                throw new BadRequestException(ex.Message);
            }

            _config.SaveConfigDictionary(new Dictionary<string, object>
            {
                [nameof(IConfigService.HygieneConnectivityCheckUrl)] = resource.ConnectivityCheckUrl,
                [nameof(IConfigService.HygieneConnectivityCheckEnabled)] = resource.ConnectivityCheckEnabled,
                [nameof(IConfigService.HygieneResumeErroredEnabled)] = resource.ResumeErroredEnabled,
                [nameof(IConfigService.HygieneProcessUnmappedQueueEnabled)] = resource.ProcessUnmappedQueueEnabled,
                [nameof(IConfigService.HygieneImportRescuePrivateEnabled)] = resource.ImportRescuePrivateEnabled
            });
            return Get();
        }
    }
}
