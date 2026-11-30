using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Hygiene;
using Radarr.Http;

namespace Radarr.Api.V3.Hygiene
{
    [V3ApiController("hygiene/health")]
    public class HygieneHealthController : Controller
    {
        private readonly IHygieneHealthService _health;

        public HygieneHealthController(IHygieneHealthService health)
        {
            _health = health;
        }

        [AllowAnonymous]
        [HttpGet("/health")]
        public IActionResult Live() => Ok(new { Status = "alive" });

        [AllowAnonymous]
        [HttpGet("/health/ready")]
        public IActionResult Ready()
        {
            var ready = _health.Snapshot().Ready;
            return StatusCode(ready ? 200 : 503, new { Status = ready ? "ready" : "not-ready" });
        }

        [HttpGet]
        [HttpGet("/health/detailed")]
        public IActionResult Detailed() => Ok(_health.Snapshot());
    }
}
