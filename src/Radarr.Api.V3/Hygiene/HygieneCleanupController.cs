using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Hygiene;
using NzbDrone.Core.Messaging.Commands;
using Radarr.Http;
using Radarr.Http.REST;

namespace Radarr.Api.V3.Hygiene
{
    public class HygieneCleanupSettingsResource
    {
        public bool Enabled { get; set; }
        public int IntervalMinutes { get; set; } = 60;
    }

    public class HygieneCleanupRequest
    {
        public string Key { get; set; }
        public string Confirmation { get; set; }
    }

    [V3ApiController("hygiene/cleanup")]
    public class HygieneCleanupController : Controller
    {
        private readonly IHygieneCleanupService _cleanup;
        private readonly IConfigService _config;
        private readonly IProvideDownloadClient _clients;
        private readonly IManageCommandQueue _commands;

        public HygieneCleanupController(IHygieneCleanupService cleanup, IConfigService config, IProvideDownloadClient clients, IManageCommandQueue commands)
        {
            _cleanup = cleanup;
            _config = config;
            _clients = clients;
            _commands = commands;
        }

        [HttpGet]
        public Ok<object> Get()
        {
            return TypedResults.Ok<object>(new
            {
                settings = new HygieneCleanupSettingsResource { Enabled = _config.HygieneCleanupEnabled, IntervalMinutes = _config.HygieneCleanupIntervalMinutes },
                actionsEnabled = _config.HygieneActionsEnabled,
                clients = _cleanup.Clients(),
                rules = _cleanup.Rules(),
                downloadClients = _clients.GetDownloadClients().Select(client => new
                {
                    id = client.Definition.Id,
                    name = client.Definition.Name,
                    supportsInventory = client is IHygieneInventoryClient,
                    supportsSeeding = client is IHygieneTransferClient
                })
            });
        }

        [HttpPut("settings")]
        public Ok<object> Settings([FromBody] HygieneCleanupSettingsResource settings)
        {
            if (settings == null || settings.IntervalMinutes < 5 || settings.IntervalMinutes > 1440)
            {
                throw new BadRequestException("Choose a cleanup interval between 5 and 1440 minutes.");
            }

            _config.SaveConfigDictionary(new Dictionary<string, object>
            {
                [nameof(IConfigService.HygieneCleanupEnabled)] = settings.Enabled,
                [nameof(IConfigService.HygieneCleanupIntervalMinutes)] = settings.IntervalMinutes
            });
            return Get();
        }

        [HttpPut("client")]
        public Ok<HygieneCleanupClient> Client([FromBody] HygieneCleanupClient client) => Guard(() => _cleanup.SaveClient(client));

        [HttpPost("rule")]
        public Ok<HygieneSeedingRule> CreateRule([FromBody] HygieneSeedingRule rule)
        {
            if (rule != null)
            {
                rule.Id = 0;
            }

            return Guard(() => _cleanup.SaveRule(rule));
        }

        [HttpPut("rule/{id:int}")]
        public Ok<HygieneSeedingRule> UpdateRule(int id, [FromBody] HygieneSeedingRule rule)
        {
            if (rule != null)
            {
                rule.Id = id;
            }

            return Guard(() => _cleanup.SaveRule(rule));
        }

        [HttpDelete("rule/{id:int}")]
        public Ok<object> DeleteRule(int id)
        {
            _cleanup.DeleteRule(id);
            return TypedResults.Ok<object>(new { });
        }

        [HttpGet("preview")]
        public Ok<HygieneCleanupPreview> Preview() => TypedResults.Ok(_cleanup.Preview());

        [HttpGet("journal")]
        public Ok<object> Journal(int before = 0, int limit = 50, bool pendingOnly = false) => TypedResults.Ok<object>(_cleanup.Journal(before, limit, pendingOnly).Select(action => new
        {
            action.Id,
            action.DownloadClientId,
            action.Title,
            action.Operation,
            action.Status,
            action.Reason,
            action.RecoveryPath,
            action.SourcePath,
            action.QuarantinePath,
            action.ClientRemovalStatus,
            action.SourceDeletionStatus,
            action.CreatedAt,
            action.UpdatedAt
        }));

        [HttpPost("run")]
        public Ok<object> Run()
        {
            _commands.Push(new HygieneCleanupCommand());
            return TypedResults.Ok<object>(new { queued = true });
        }

        [HttpPost("action")]
        public Ok<HygieneCleanupAction> Action([FromBody] HygieneCleanupRequest request) => Guard(() => _cleanup.Run(request?.Key));

        [HttpPost("journal/{id:int}/restore")]
        public Ok<HygieneCleanupAction> Restore(int id) => Guard(() => _cleanup.Restore(id));

        [HttpPost("journal/{id:int}/purge")]
        public Ok<HygieneCleanupAction> Purge(int id, [FromBody] HygieneCleanupRequest request)
        {
            if (request?.Confirmation != "DELETE QUARANTINED FILES")
            {
                throw new BadRequestException("Explicit confirmation is required to permanently delete quarantined files.");
            }

            return Guard(() => _cleanup.Purge(id));
        }

        private static Ok<T> Guard<T>(Func<T> operation)
        {
            try
            {
                return TypedResults.Ok(operation());
            }
            catch (ArgumentException ex)
            {
                throw new BadRequestException(ex.Message);
            }
            catch (IOException)
            {
                throw new BadRequestException("The filesystem changed or could not be verified. Refresh and review the recorded paths.");
            }
        }
    }
}
