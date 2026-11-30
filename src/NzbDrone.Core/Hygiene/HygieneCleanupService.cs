using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ThingiProvider.Events;

namespace NzbDrone.Core.Hygiene
{
    public interface IHygieneCleanupService
    {
        List<HygieneSeedingRule> Rules();
        HygieneSeedingRule SaveRule(HygieneSeedingRule rule);
        void DeleteRule(int id);
        List<HygieneCleanupClient> Clients();
        HygieneCleanupClient SaveClient(HygieneCleanupClient client);
        List<HygieneCleanupAction> Journal(int before = 0, int limit = 50, bool pendingOnly = false);
        HygieneCleanupPreview Preview();
        HygieneCleanupAction Run(string key);
        HygieneCleanupAction Restore(int id);
        HygieneCleanupAction Purge(int id);
    }

    public partial class HygieneCleanupService : IHygieneCleanupService, IExecute<HygieneCleanupCommand>, IHandle<ProviderDeletedEvent<IDownloadClient>>
    {
        private readonly IHygieneSeedingRuleRepository _rules;
        private readonly IHygieneCleanupClientRepository _settings;
        private readonly IHygieneCleanupActionRepository _actions;
        private readonly IHygieneDeadStateRepository _dead;
        private readonly IProvideDownloadClient _clients;
        private readonly ITrackedDownloadService _tracked;
        private readonly IHygieneEventService _activity;
        private readonly IConfigService _config;
        private readonly IHygieneConnectivityService _connectivity;
        private readonly IHygieneScheduleService _schedules;
        private readonly IHygieneCleanupFileSystem _files;
        private readonly Logger _logger;
        private readonly object _gate = new();

        public HygieneCleanupService(IHygieneSeedingRuleRepository rules,
                                     IHygieneCleanupClientRepository settings,
                                     IHygieneCleanupActionRepository actions,
                                     IHygieneDeadStateRepository dead,
                                     IProvideDownloadClient clients,
                                     ITrackedDownloadService tracked,
                                     IConfigService config,
                                     IHygieneConnectivityService connectivity,
                                     IHygieneScheduleService schedules,
                                     IHygieneCleanupFileSystem files,
                                     IHygieneEventService activity,
                                     Logger logger)
        {
            _rules = rules;
            _settings = settings;
            _actions = actions;
            _dead = dead;
            _clients = clients;
            _tracked = tracked;
            _config = config;
            _connectivity = connectivity;
            _schedules = schedules;
            _files = files;
            _logger = logger;
            _activity = activity;
        }

        public List<HygieneSeedingRule> Rules() => _rules.All().OrderBy(rule => rule.Priority).ThenBy(rule => rule.Id).ToList();
        public List<HygieneCleanupClient> Clients() => _settings.All().ToList();
        public List<HygieneCleanupAction> Journal(int before = 0, int limit = 50, bool pendingOnly = false)
        {
            lock (_gate)
            {
                if (before <= 0 && _actions.Pending().Any(action => action.Status != "quarantined"))
                {
                    Reconcile(Inventory());
                }

                return _actions.Recent(limit, Math.Max(0, before), pendingOnly);
            }
        }

        public HygieneSeedingRule SaveRule(HygieneSeedingRule rule)
        {
            lock (_gate)
            {
                HygieneSeedingPolicy.Validate(rule);
                if (rule.DownloadClientId != 0 && _clients.GetDownloadClients().SingleOrDefault(client => client.Definition.Id == rule.DownloadClientId) is not IHygieneTransferClient)
                {
                    throw new ArgumentException("Choose a torrent client that supports download cleanup.");
                }

                if (rule.Id != 0 && _rules.Find(rule.Id) == null)
                {
                    throw new ArgumentException("The seeding rule no longer exists.");
                }

                return rule.Id == 0 ? _rules.Insert(rule) : _rules.Update(rule);
            }
        }

        public void DeleteRule(int id)
        {
            lock (_gate)
            {
                _rules.Delete(id);
            }
        }

        public HygieneCleanupClient SaveClient(HygieneCleanupClient client)
        {
            lock (_gate)
            {
                if (client == null || client.DownloadClientId <= 0 || _clients.GetDownloadClients().SingleOrDefault(item => item.Definition.Id == client.DownloadClientId) is not IHygieneInventoryClient ||
                    client.MinimumAgeHours < 1 || client.MinimumAgeHours > 87600 || client.DeadStrikeLimit < 3 || client.DeadStrikeLimit > 100 ||
                    (client.PurgeAfterHours.HasValue && (client.PurgeAfterHours < 24 || client.PurgeAfterHours > 87600)) ||
                    (client.OrphanEnabled && (HygieneCleanupFileSystem.Paths(client.ScanRoots).Length == 0 || string.IsNullOrWhiteSpace(client.QuarantineRoot))) ||
                    (client.UnlinkedEnabled && (HygieneSeedingPolicy.Values(client.UnlinkedCategories).Length == 0 || !ValidTarget(client.UnlinkedTarget))) ||
                    (client.DeadEnabled && (HygieneSeedingPolicy.Values(client.DeadCategories).Length == 0 || !ValidTarget(client.DeadTarget))) ||
                    HygieneSeedingPolicy.Values(client.ExcludePatterns).Any(pattern => pattern.Length > 256 || pattern.Contains('/') || pattern.Contains('\\')))
                {
                    throw new ArgumentException("Configure a supported client, explicit categories and folders, and valid age and strike limits.");
                }

                var downloadClient = _clients.Get(client.DownloadClientId);
                if ((client.UnlinkedEnabled || client.DeadEnabled) && (downloadClient is not IHygieneTransferClient transferClient ||
                    ((client.UnlinkedUseTag || client.DeadUseTag) && !transferClient.SupportsHygieneTags)))
                {
                    throw new ArgumentException("This client does not support the selected torrent marking operation.");
                }

                var existing = Clients().SingleOrDefault(setting => setting.DownloadClientId == client.DownloadClientId);
                client.Id = existing?.Id ?? 0;
                _files.ValidateRoots(Clients().Where(setting => setting.DownloadClientId != client.DownloadClientId).Append(client));
                return client.Id == 0 ? _settings.Insert(client) : _settings.Update(client);
            }
        }

        public void Handle(ProviderDeletedEvent<IDownloadClient> message)
        {
            lock (_gate)
            {
                foreach (var client in Clients().Where(client => client.DownloadClientId == message.ProviderId))
                {
                    _settings.Delete(client.Id);
                }

                foreach (var rule in Rules().Where(rule => rule.DownloadClientId == message.ProviderId))
                {
                    _rules.Delete(rule.Id);
                }

                _dead.DeleteMany(_dead.All().Where(state => state.DownloadClientId == message.ProviderId).Select(state => state.Id));

                // Keep action records and recovery paths after the client is removed.
            }
        }

        private static bool ValidTarget(string target) => !string.IsNullOrWhiteSpace(target) && target.Length <= 100 &&
            !target.Any(character => char.IsControl(character) || character is ',' or '/' or '\\');

        private List<HygieneClientInventory> Inventory()
        {
            var results = new List<HygieneClientInventory>();
            foreach (var client in _clients.GetDownloadClients())
            {
                var result = new HygieneClientInventory { DownloadClientId = client.Definition.Id, Name = client.Definition.Name };
                results.Add(result);
                try
                {
                    if (client is not IHygieneInventoryClient inventoryClient)
                    {
                        result.Error = "This client cannot provide the complete inventory required for cleanup.";
                        continue;
                    }

                    result.Transfers = inventoryClient.GetHygieneTransfers();
                    if (result.Transfers == null || result.Transfers.Any(item => item == null || string.IsNullOrWhiteSpace(item.DownloadId)) ||
                        result.Transfers.Select(item => item.DownloadId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Transfers.Count)
                    {
                        throw new IOException("Incomplete client inventory.");
                    }

                    foreach (var item in result.Transfers)
                    {
                        HygieneCleanupFileSystem.FullPath(item.ContentPath);
                    }

                    result.SupportsSeeding = client is IHygieneTransferClient;
                    result.SupportsTags = client is IHygieneTransferClient transferClient && transferClient.SupportsHygieneTags;
                    result.Available = true;
                }
                catch (Exception)
                {
                    result.Available = false;
                    result.Transfers = new();
                    result.Error = "The complete client inventory or local paths could not be verified. Check connection and remote path mappings.";
                }
            }

            return results;
        }

        public HygieneCleanupPreview Preview()
        {
            lock (_gate)
            {
                return BuildPreview(Inventory());
            }
        }

        private HygieneCleanupPreview BuildPreview(List<HygieneClientInventory> inventory)
        {
            var now = DateTime.UtcNow;
            var preview = new HygieneCleanupPreview
            {
                GeneratedAt = now,
                ActionsEnabled = _config.HygieneCleanupEnabled && _config.HygieneActionsEnabled,
                ConnectivityUnavailable = _connectivity.IsUnavailable(),
                Clients = inventory
            };
            var settings = Clients();
            var rules = Rules();
            var states = _dead.All().ToList();
            string rootError = null;
            try
            {
                _files.ValidateRoots(settings);
            }
            catch (Exception)
            {
                rootError = "Configured folders are inaccessible, overlap, or include a protected library/application path.";
            }

            foreach (var client in settings)
            {
                var snapshot = inventory.SingleOrDefault(item => item.DownloadClientId == client.DownloadClientId);
                if (snapshot?.Available != true)
                {
                    continue;
                }

                foreach (var torrent in snapshot.Transfers.Where(item => !item.DownloadId.StartsWith("reserved:", StringComparison.Ordinal)))
                {
                    if (HygieneSeedingPolicy.Values(client.IgnoredDownloads).Contains(torrent.DownloadId, StringComparer.OrdinalIgnoreCase) ||
                        HygieneSeedingPolicy.Values(client.IgnoredDownloads).Contains(torrent.Title, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (snapshot.SupportsSeeding)
                    {
                        var rule = HygieneSeedingPolicy.Match(rules, client.DownloadClientId, torrent);
                        if (rule != null)
                        {
                            var candidate = Candidate(snapshot, torrent, rule.Action);
                            candidate.RuleId = rule.Id;
                            candidate.RuleName = rule.Name;
                            candidate.DeleteSourceFiles = rule.DeleteSourceFiles;
                            var reason = HygieneSeedingPolicy.HoldReason(rule, torrent, now);
                            if (reason == null && rule.Action == "delete")
                            {
                                reason = ImportHold(torrent.DownloadId);
                            }

                            if (reason == null && rule.DeleteSourceFiles)
                            {
                                reason = rootError ?? FileHold(torrent.ContentPath, client, inventory, torrent.DownloadId, false, now);
                            }

                            Finish(preview, candidate, client, reason, "The first matching seeding rule has reached its retention limits.");
                        }

                        AddMarkCandidates(preview, snapshot, client, torrent, states, rootError);
                    }
                }

                if (client.OrphanEnabled)
                {
                    foreach (var root in HygieneCleanupFileSystem.Paths(client.ScanRoots))
                    {
                        try
                        {
                            foreach (var path in _files.Candidates(root))
                            {
                                var candidate = Candidate(snapshot, new HygieneTransfer { Title = Path.GetFileName(path), ContentPath = path }, "quarantine");
                                var reason = rootError ?? FileHold(path, client, inventory, null, true, now);
                                Finish(preview, candidate, client, reason, "Old, unclaimed content can be moved into quarantine for review.");
                            }
                        }
                        catch (Exception)
                        {
                            var candidate = Candidate(snapshot, new HygieneTransfer { Title = "Unavailable scan folder", ContentPath = root }, "quarantine");
                            Finish(preview, candidate, client, "The scan folder could not be read safely.", null);
                        }
                    }
                }
            }

            return preview;
        }

        private void AddMarkCandidates(HygieneCleanupPreview preview, HygieneClientInventory snapshot, HygieneCleanupClient client, HygieneTransfer torrent, List<HygieneDeadState> states, string rootError)
        {
            if (client.UnlinkedEnabled && torrent.Completed && HygieneSeedingPolicy.CategoryMatches(client.UnlinkedCategories, torrent.Category))
            {
                var candidate = Candidate(snapshot, torrent, "mark-unlinked");
                candidate.Target = client.UnlinkedTarget;
                candidate.UseTag = client.UnlinkedUseTag;
                var reason = MarkHold(snapshot, torrent, candidate) ?? ImportHold(torrent.DownloadId) ?? rootError;
                if (reason == null)
                {
                    try
                    {
                        if (_files.HasExternalLinks(torrent.ContentPath, HygieneCleanupFileSystem.Paths(client.IgnoredLinkRoots)))
                        {
                            reason = "A hardlink outside the ignored folders still exists.";
                        }
                    }
                    catch (Exception)
                    {
                        reason = "The complete file list and hardlink counts could not be verified.";
                    }
                }

                Finish(preview, candidate, client, reason, "The completed download has no remaining external hardlinks.");
            }

            if (client.DeadEnabled && HygieneSeedingPolicy.CategoryMatches(client.DeadCategories, torrent.Category))
            {
                var candidate = Candidate(snapshot, torrent, "mark-dead");
                candidate.Target = client.DeadTarget;
                candidate.UseTag = client.DeadUseTag;
                candidate.Strikes = states.SingleOrDefault(state => state.DownloadClientId == client.DownloadClientId &&
                    state.DownloadId.Equals(torrent.DownloadId, StringComparison.OrdinalIgnoreCase))?.Strikes ?? 0;
                candidate.StrikeLimit = client.DeadStrikeLimit;
                var reason = MarkHold(snapshot, torrent, candidate) ?? ImportHold(torrent.DownloadId);
                if (reason == null && torrent.Seeders != 0 && torrent.TrackerUnregistered != true)
                {
                    reason = "The client has not confirmed zero seeders or an unregistered tracker.";
                }

                if (reason == null && candidate.Strikes < client.DeadStrikeLimit)
                {
                    reason = "Waiting for repeated dead-torrent observations.";
                }

                Finish(preview, candidate, client, reason, "Repeated observations confirm a dead torrent.");
            }
        }

        private static string MarkHold(HygieneClientInventory client, HygieneTransfer torrent, HygieneCleanupCandidate candidate)
        {
            if (candidate.UseTag && !client.SupportsTags)
            {
                return "This client cannot apply tags.";
            }

            if ((candidate.UseTag && torrent.Tags.Contains(candidate.Target, StringComparer.OrdinalIgnoreCase)) ||
                (!candidate.UseTag && string.Equals(torrent.Category, candidate.Target, StringComparison.OrdinalIgnoreCase)))
            {
                return "The requested tag or category is already applied.";
            }

            return null;
        }

        private string ImportHold(string downloadId)
        {
            return _tracked.GetTrackedDownloads().Any(item => item.DownloadItem != null &&
                string.Equals(item.DownloadItem.DownloadId, downloadId, StringComparison.OrdinalIgnoreCase) &&
                item.State is not (TrackedDownloadState.Imported or TrackedDownloadState.Ignored))
                ? "Plattarr is still tracking this download for import or recovery." : null;
        }

        private string FileHold(string path, HygieneCleanupClient client, List<HygieneClientInventory> inventory, string ownDownloadId, bool requireAge, DateTime now)
        {
            try
            {
                if (inventory.Count == 0 || inventory.Any(item => !item.Available))
                {
                    return "Every enabled download client must provide a complete inventory before files can change.";
                }

                if (!HygieneCleanupFileSystem.Paths(client.ScanRoots).Any(root => HygieneCleanupFileSystem.Within(path, root) &&
                    !string.Equals(HygieneCleanupFileSystem.FullPath(path), HygieneCleanupFileSystem.FullPath(root), StringComparison.OrdinalIgnoreCase)))
                {
                    return "The content must be strictly inside an explicit download scan folder.";
                }

                if (HygieneCleanupFileSystem.Excluded(path, client.ExcludePatterns))
                {
                    return "An exclusion pattern protects this content.";
                }

                if (Claimed(path, inventory, client.DownloadClientId, ownDownloadId))
                {
                    return "A download client still claims this path, an ancestor, or a child path.";
                }

                var stamps = _files.Snapshot(path);
                if (stamps.Any(file => !file.Directory && file.Links != 1))
                {
                    return "Hardlinked files are protected from source deletion and quarantine.";
                }

                if (stamps.Any(file => HygieneCleanupFileSystem.Excluded(file.RelativePath, client.ExcludePatterns)))
                {
                    return "An exclusion pattern protects a file inside this content.";
                }

                if (requireAge && stamps.Any(file => new DateTime(file.Modified, DateTimeKind.Utc) > now.AddHours(-client.MinimumAgeHours)))
                {
                    return "Some content is newer than the minimum orphan age.";
                }

                return null;
            }
            catch (Exception)
            {
                return "The path, age, or complete filesystem identity could not be verified safely.";
            }
        }

        private static bool Claimed(string path, IEnumerable<HygieneClientInventory> inventory, int ownClientId = 0, string ownDownloadId = null)
        {
            return inventory.Any(client => client.Transfers.Any(item =>
                !(client.DownloadClientId == ownClientId && ownDownloadId != null && string.Equals(item.DownloadId, ownDownloadId, StringComparison.OrdinalIgnoreCase)) &&
                (item.ProtectRootOnly ? HygieneCleanupFileSystem.Within(item.ContentPath, path) : HygieneCleanupFileSystem.Overlaps(path, item.ContentPath))));
        }

        private static HygieneCleanupCandidate Candidate(HygieneClientInventory client, HygieneTransfer torrent, string operation)
        {
            return new HygieneCleanupCandidate
            {
                Key = $"{client.DownloadClientId}:{operation}:{torrent.DownloadId ?? torrent.ContentPath}",
                DownloadClientId = client.DownloadClientId,
                DownloadClient = client.Name,
                DownloadId = torrent.DownloadId,
                Title = torrent.Title,
                SourcePath = torrent.ContentPath,
                Operation = operation
            };
        }

        private static void Finish(HygieneCleanupPreview preview, HygieneCleanupCandidate candidate, HygieneCleanupClient client, string hold, string eligibleReason)
        {
            candidate.Eligible = hold == null && !preview.ConnectivityUnavailable;
            candidate.WouldAct = candidate.Eligible && client.Enabled && preview.ActionsEnabled;
            candidate.Reason = preview.ConnectivityUnavailable ? "The Internet connectivity check is holding cleanup." : hold ?? eligibleReason;
            preview.Candidates.Add(candidate);
        }
    }
}
