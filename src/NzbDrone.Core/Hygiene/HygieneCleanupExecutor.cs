using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Hygiene
{
    public partial class HygieneCleanupService
    {
        public void Execute(HygieneCleanupCommand message)
        {
            lock (_gate)
            {
                if (!_config.HygieneCleanupEnabled)
                {
                    return;
                }

                if (message.Trigger == CommandTrigger.Scheduled && _schedules.IsCustom("cleanup") && !_schedules.TryAcquire("cleanup", DateTime.UtcNow))
                {
                    return;
                }

                if (_connectivity.IsUnavailable(true))
                {
                    return;
                }

                var inventory = Inventory();
                Reconcile(inventory);
                ObserveDead(inventory);
                if (!_config.HygieneActionsEnabled)
                {
                    return;
                }

                foreach (var candidate in BuildPreview(inventory).Candidates.Where(item => item.WouldAct).Take(100))
                {
                    try
                    {
                        Run(candidate.Key);
                    }
                    catch (ArgumentException)
                    {
                        // A fresh hold is expected when another action changes the inventory.
                    }
                }

                foreach (var action in _actions.Pending().Where(action => action.Operation == "quarantine" && action.Status == "quarantined").ToList())
                {
                    var client = Clients().SingleOrDefault(client => client.DownloadClientId == action.DownloadClientId);
                    if (client?.Enabled == true && client.OrphanEnabled && client.PurgeAfterHours.HasValue &&
                        DateTime.UtcNow - action.UpdatedAt >= TimeSpan.FromHours(client.PurgeAfterHours.Value))
                    {
                        try
                        {
                            Purge(action.Id);
                        }
                        catch (ArgumentException)
                        {
                            // Leave changed or newly claimed quarantine content available for review.
                        }
                    }
                }
            }
        }

        private void ObserveDead(List<HygieneClientInventory> inventory)
        {
            var now = DateTime.UtcNow;
            var states = _dead.All().ToList();
            foreach (var client in Clients().Where(client => client.Enabled && client.DeadEnabled))
            {
                var snapshot = inventory.SingleOrDefault(item => item.DownloadClientId == client.DownloadClientId && item.Available);
                if (snapshot == null)
                {
                    continue;
                }

                foreach (var torrent in snapshot.Transfers.Where(torrent => HygieneSeedingPolicy.CategoryMatches(client.DeadCategories, torrent.Category)))
                {
                    var state = states.SingleOrDefault(item => item.DownloadClientId == client.DownloadClientId &&
                        item.DownloadId.Equals(torrent.DownloadId, StringComparison.OrdinalIgnoreCase));
                    if (torrent.Seeders != 0 && torrent.TrackerUnregistered != true)
                    {
                        if (state != null && torrent.Seeders > 0 && torrent.TrackerUnregistered == false)
                        {
                            _dead.Delete(state.Id);
                        }

                        continue;
                    }

                    if (state != null && now - state.LastObservedAt < TimeSpan.FromMinutes(Math.Clamp(_config.HygieneCleanupIntervalMinutes, 5, 1440)))
                    {
                        continue;
                    }

                    var previousStrikes = state?.Strikes ?? 0;
                    state ??= new HygieneDeadState { DownloadClientId = client.DownloadClientId, DownloadId = torrent.DownloadId.ToUpperInvariant() };
                    state.Strikes = Math.Min(client.DeadStrikeLimit, state.Strikes + 1);
                    state.LastObservedAt = now;
                    if (state.Id == 0)
                    {
                        _dead.Insert(state);
                    }
                    else
                    {
                        _dead.Update(state);
                    }

                    if (state.Strikes > previousStrikes)
                    {
                        _activity.Record(new HygieneEventEntry
                        {
                            DeduplicationKey = $"dead:{state.Id}:{state.LastObservedAt:O}",
                            EventType = "DeadTorrentStrike", ReferenceId = state.Id, Reason = "dead-tracker"
                        });
                    }
                }

                foreach (var stale in states.Where(state => state.DownloadClientId == client.DownloadClientId &&
                    !snapshot.Transfers.Any(torrent => torrent.DownloadId.Equals(state.DownloadId, StringComparison.OrdinalIgnoreCase))))
                {
                    _dead.Delete(stale.Id);
                }
            }
        }

        public HygieneCleanupAction Run(string key)
        {
            lock (_gate)
            {
                var inventory = Inventory();
                Reconcile(inventory);
                var candidate = BuildPreview(inventory).Candidates.SingleOrDefault(item => item.Key == key);
                if (candidate?.WouldAct != true || _connectivity.IsUnavailable(true))
                {
                    throw new ArgumentException("This cleanup action is currently held. Refresh the preview to see why.");
                }

                var pending = _actions.Pending().OrderByDescending(action => action.Id).FirstOrDefault(action => action.DownloadClientId == candidate.DownloadClientId &&
                    action.DownloadId == candidate.DownloadId && action.SourcePath == candidate.SourcePath && action.Operation == candidate.Operation &&
                    action.Status is "prepared" or "requested" or "review" or "quarantined" or "purging");
                if (pending != null)
                {
                    return pending;
                }

                var client = Clients().Single(item => item.DownloadClientId == candidate.DownloadClientId);
                var now = DateTime.UtcNow;
                var action = new HygieneCleanupAction
                {
                    DownloadClientId = candidate.DownloadClientId,
                    DownloadId = candidate.DownloadId,
                    RuleId = candidate.RuleId,
                    Title = candidate.Title,
                    Operation = candidate.Operation,
                    Status = "prepared",
                    Reason = candidate.Reason,
                    SourcePath = candidate.SourcePath,
                    CreatedAt = now,
                    UpdatedAt = now,
                    ClientRemovalStatus = candidate.Operation == "delete" ? "not-requested" : "not-applicable",
                    SourceDeletionStatus = "not-requested"
                };

                if (candidate.Operation == "quarantine")
                {
                    action.QuarantinePath = Path.Combine(client.QuarantineRoot, Guid.NewGuid().ToString("N"));
                    action.Manifest = _files.Snapshot(candidate.SourcePath).ToJson();
                    action.RecoveryPath = "Restore returns this content to its original path without overwriting existing files.";
                }
                else if (candidate.Operation.StartsWith("mark-", StringComparison.Ordinal))
                {
                    action.Manifest = new HygieneCleanupMark { Target = candidate.Target, UseTag = candidate.UseTag }.ToJson();
                }

                _actions.Insert(action);
                try
                {
                    // Both configuration and fresh client signals are checked at the action boundary.
                    if (!_config.HygieneActionsEnabled || !_config.HygieneCleanupEnabled || _connectivity.IsUnavailable(true))
                    {
                        action.Status = "cancelled";
                        action.Reason = "Cleanup was disabled or connectivity changed before the request.";
                        return SaveAction(action);
                    }

                    var fresh = Inventory();
                    var verified = BuildPreview(fresh).Candidates.SingleOrDefault(item => item.Key == key);
                    if (verified?.WouldAct != true)
                    {
                        action.Status = "cancelled";
                        action.Reason = "The current client or filesystem observation no longer authorizes this action.";
                        return SaveAction(action);
                    }

                    if (candidate.Operation == "quarantine")
                    {
                        var expected = Json.Deserialize<List<HygieneFileStamp>>(action.Manifest);
                        if (!HygieneCleanupFileSystem.Same(expected, _files.Snapshot(action.SourcePath)))
                        {
                            throw new IOException("Content changed before quarantine.");
                        }

                        _files.Move(action.SourcePath, action.QuarantinePath);
                        action.Status = "quarantined";
                        action.Reason = "Content was moved into quarantine. It has not been deleted.";
                    }
                    else
                    {
                        var downloadClient = _clients.Get(candidate.DownloadClientId);
                        var transferClient = downloadClient as IHygieneTransferClient ?? throw new InvalidOperationException();
                        action.Status = "requested";
                        action.ClientRemovalStatus = candidate.Operation == "delete" ? "requested" : "not-applicable";
                        action.SourceDeletionStatus = candidate.DeleteSourceFiles ? "requested-unverified" : "not-requested";
                        action.RecoveryPath = "The request is recorded. Later observations verify its result; an uncertain request is never blindly replayed.";
                        SaveAction(action);
                        switch (candidate.Operation)
                        {
                            case "stop":
                                transferClient.SetHygieneStopped(candidate.DownloadId, true);
                                break;
                            case "delete":
                                downloadClient.RemoveItem(
                                    new DownloadClientItem
                                {
                                    DownloadId = candidate.DownloadId,
                                    Title = candidate.Title,
                                    OutputPath = new OsPath(candidate.SourcePath)
                                },
                                    candidate.DeleteSourceFiles);
                                break;
                            case "mark-unlinked":
                            case "mark-dead":
                                transferClient.MarkHygieneTransfer(candidate.DownloadId, candidate.Target, candidate.UseTag);
                                break;
                        }

                        ObserveResult(action, Inventory());
                    }
                }
                catch (Exception)
                {
                    action.Status = "review";
                    action.Reason = "The operation could not be fully verified. Review the client and recorded paths before taking further action.";
                    action.RecoveryPath = "Refresh the journal after checking the client. For a quarantine interruption, original and quarantine paths determine recovery; no overwrite or automatic replay is allowed.";
                    _logger.Warn("Hygiene cleanup action {0} needs review; no automatic retry was issued", action.Id);
                }

                return SaveAction(action);
            }
        }

        private HygieneCleanupAction SaveAction(HygieneCleanupAction action)
        {
            action.UpdatedAt = DateTime.UtcNow;
            var saved = _actions.Update(action);
            var eventType = action.Status switch
            {
                "quarantined" => "OrphanQuarantined", "restored" => "OrphanRestored", "purged" => "OrphanPurged",
                "completed" => action.Operation switch { "delete" => "DownloadCleaned", "stop" => "DownloadStopped", _ => "CategoryChanged" },
                _ => null
            };
            if (eventType != null)
            {
                _activity.Record(new HygieneEventEntry
                {
                    DeduplicationKey = $"cleanup:{action.Id}:{action.Status}", EventType = eventType,
                    ReferenceId = action.Id, Reason = action.Operation
                });
            }

            return saved;
        }

        private void Reconcile(List<HygieneClientInventory> inventory)
        {
            foreach (var action in _actions.Pending().Where(action => action.Status is "prepared" or "requested" or "review" or "purging" or "restoring" ||
                (action.Status == "completed" && action.SourceDeletionStatus is "still-present" or "unverified")))
            {
                var previous = action.Status;
                var previousDeletion = action.SourceDeletionStatus;
                if (action.Operation == "quarantine")
                {
                    try
                    {
                        if (action.Status == "restoring" && !_files.Exists(action.QuarantinePath) && _files.Exists(action.SourcePath) &&
                            HygieneCleanupFileSystem.Same(Json.Deserialize<List<HygieneFileStamp>>(action.Manifest), _files.Snapshot(action.SourcePath)))
                        {
                            action.Status = "restored";
                            action.Reason = "The recorded restore was confirmed after an interruption.";
                        }
                        else if (!_files.Exists(action.SourcePath) && _files.Exists(action.QuarantinePath) &&
                            HygieneCleanupFileSystem.Same(Json.Deserialize<List<HygieneFileStamp>>(action.Manifest), _files.Snapshot(action.QuarantinePath)))
                        {
                            action.Status = "quarantined";
                            action.Reason = "The recorded move was confirmed after an interruption.";
                        }
                        else if (action.Status == "purging" && !_files.Exists(action.QuarantinePath))
                        {
                            action.Status = "purged";
                            action.SourceDeletionStatus = "observed-absent";
                        }
                        else
                        {
                            action.Status = "review";
                        }
                    }
                    catch (Exception)
                    {
                        action.Status = "review";
                    }
                }
                else
                {
                    ObserveResult(action, inventory);
                }

                if (action.Status != previous || action.SourceDeletionStatus != previousDeletion)
                {
                    SaveAction(action);
                }
            }
        }

        private void ObserveResult(HygieneCleanupAction action, List<HygieneClientInventory> inventory)
        {
            var client = inventory.SingleOrDefault(item => item.DownloadClientId == action.DownloadClientId && item.Available);
            if (client == null)
            {
                return;
            }

            var torrent = client.Transfers.SingleOrDefault(item => item.DownloadId.Equals(action.DownloadId, StringComparison.OrdinalIgnoreCase));
            var verified = false;
            if (action.Operation == "delete" && torrent == null)
            {
                action.ClientRemovalStatus = "observed-removed";
                verified = true;
                if (action.SourceDeletionStatus is "requested-unverified" or "still-present" or "unverified")
                {
                    // An accepted removal request is not evidence of filesystem deletion.
                    try
                    {
                        action.SourceDeletionStatus = _files.Exists(action.SourcePath) ? "still-present" : "observed-absent";
                    }
                    catch (Exception)
                    {
                        action.SourceDeletionStatus = "unverified";
                    }
                }
            }
            else if (action.Operation == "stop" && torrent?.Stopped == true)
            {
                verified = true;
            }
            else if (action.Operation.StartsWith("mark-", StringComparison.Ordinal) && torrent != null)
            {
                var mark = Json.Deserialize<HygieneCleanupMark>(action.Manifest);
                verified = mark.UseTag ? torrent.Tags.Contains(mark.Target, StringComparer.OrdinalIgnoreCase) :
                    string.Equals(torrent.Category, mark.Target, StringComparison.OrdinalIgnoreCase);
            }

            if (verified)
            {
                action.Status = "completed";
                action.Reason = "A later client observation confirmed the requested operation.";
            }
        }

        public HygieneCleanupAction Restore(int id)
        {
            lock (_gate)
            {
                Reconcile(Inventory());
                var action = _actions.Find(id);
                if (action?.Operation != "quarantine" || action.Status != "quarantined" || _files.Exists(action.SourcePath))
                {
                    throw new ArgumentException("Only intact quarantined content with an empty original destination can be restored.");
                }

                _files.ValidateRoots(Clients());
                var client = Clients().SingleOrDefault(item => item.DownloadClientId == action.DownloadClientId);
                ValidateQuarantineLocation(action, client);
                if (!HygieneCleanupFileSystem.Paths(client.ScanRoots).Any(root => HygieneCleanupFileSystem.Within(action.SourcePath, root)))
                {
                    throw new ArgumentException("The original scan folder is no longer configured; review the recorded paths manually.");
                }

                var inventory = Inventory();
                if (inventory.Count == 0 || inventory.Any(item => !item.Available) || Claimed(action.SourcePath, inventory) ||
                    !HygieneCleanupFileSystem.Same(Json.Deserialize<List<HygieneFileStamp>>(action.Manifest), _files.Snapshot(action.QuarantinePath)))
                {
                    throw new ArgumentException("Content changed or a client inventory could not confirm a safe restore destination.");
                }

                action.Status = "restoring";
                SaveAction(action);
                _files.Move(action.QuarantinePath, action.SourcePath);
                action.Status = "restored";
                action.Reason = "Quarantined content was restored to its original path.";
                return SaveAction(action);
            }
        }

        public HygieneCleanupAction Purge(int id)
        {
            lock (_gate)
            {
                var action = _actions.Find(id);
                var client = Clients().SingleOrDefault(item => item.DownloadClientId == action?.DownloadClientId);
                if (action?.Operation != "quarantine" || action.Status != "quarantined" || client?.Enabled != true || !client.OrphanEnabled ||
                    !_config.HygieneActionsEnabled || !_config.HygieneCleanupEnabled || _connectivity.IsUnavailable(true))
                {
                    throw new ArgumentException("Purge is held by the current cleanup settings or quarantine state.");
                }

                _files.ValidateRoots(Clients());
                ValidateQuarantineLocation(action, client);
                var inventory = Inventory();
                if (inventory.Count == 0 || inventory.Any(item => !item.Available) || Claimed(action.QuarantinePath, inventory) || Claimed(action.SourcePath, inventory))
                {
                    throw new ArgumentException("Complete client inventories must confirm the quarantined and original paths are unclaimed.");
                }

                var manifest = Json.Deserialize<List<HygieneFileStamp>>(action.Manifest);
                if (!HygieneCleanupFileSystem.Same(manifest, _files.Snapshot(action.QuarantinePath)))
                {
                    throw new ArgumentException("Quarantined content changed. Review it manually before deleting anything.");
                }

                action.Status = "purging";
                SaveAction(action);
                try
                {
                    _files.Purge(action.QuarantinePath, manifest);
                    action.Status = "purged";
                    action.SourceDeletionStatus = "observed-absent";
                    action.Reason = "The verified quarantined files were permanently deleted.";
                }
                catch (Exception)
                {
                    action.Status = "review";
                    action.Reason = "Purge stopped before completion. Remaining files were preserved for manual review.";
                }

                return SaveAction(action);
            }
        }

        private static void ValidateQuarantineLocation(HygieneCleanupAction action, HygieneCleanupClient client)
        {
            if (client == null || string.IsNullOrWhiteSpace(client.QuarantineRoot) ||
                !HygieneCleanupFileSystem.Within(action.QuarantinePath, client.QuarantineRoot) ||
                HygieneCleanupFileSystem.FullPath(Path.GetDirectoryName(action.QuarantinePath)) != HygieneCleanupFileSystem.FullPath(client.QuarantineRoot))
            {
                throw new ArgumentException("The quarantine folder changed. Review the recorded paths before continuing.");
            }
        }
    }

    public class HygieneCleanupMark
    {
        public string Target { get; set; }
        public bool UseTag { get; set; }
    }
}
