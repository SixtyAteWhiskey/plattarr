using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using NzbDrone.Core.Hygiene;
using Radarr.Http;
using Radarr.Http.REST;

namespace Radarr.Api.V3.Hygiene
{
    public class HygieneScheduleResource
    {
        public List<HygieneScheduleRule> Schedules { get; set; }
    }

    [V3ApiController("hygiene/schedules")]
    public class HygieneScheduleController : Controller
    {
        private readonly IHygieneScheduleService _schedules;

        public HygieneScheduleController(IHygieneScheduleService schedules)
        {
            _schedules = schedules;
        }

        [HttpGet]
        public Ok<object> Get()
        {
            try
            {
                return TypedResults.Ok<object>(new { schedules = _schedules.Read(), timeZone = TimeZoneInfo.Local.Id });
            }
            catch (Exception error) when (error is ArgumentException or JsonException)
            {
                throw new BadRequestException("Stored schedules are invalid. Save all four schedules again to repair them.");
            }
        }

        [HttpPut]
        public Ok<object> Update([FromBody] HygieneScheduleResource resource)
        {
            try
            {
                _schedules.Save(resource?.Schedules, DateTime.UtcNow);
                return Get();
            }
            catch (ArgumentException error)
            {
                throw new BadRequestException(error.Message);
            }
        }
    }
}
