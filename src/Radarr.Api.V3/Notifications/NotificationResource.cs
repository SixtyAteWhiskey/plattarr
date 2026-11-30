using System.Collections.Generic;
using NzbDrone.Core.Notifications;

namespace Radarr.Api.V3.Notifications
{
    public class NotificationResource : ProviderResource<NotificationResource>
    {
        public List<string> HygieneEvents { get; set; } = new();
        public bool SupportsOnHygiene { get; set; }
        public string Link { get; set; }
        public bool OnGrab { get; set; }
        public bool OnDownload { get; set; }
        public bool OnUpgrade { get; set; }
        public bool OnRename { get; set; }
        public bool OnMovieAdded { get; set; }
        public bool OnMovieDelete { get; set; }
        public bool OnMovieFileDelete { get; set; }
        public bool OnMovieFileDeleteForUpgrade { get; set; }
        public bool OnHealthIssue { get; set; }
        public bool IncludeHealthWarnings { get; set; }
        public bool OnHealthRestored { get; set; }
        public bool OnApplicationUpdate { get; set; }
        public bool OnManualInteractionRequired { get; set; }
        public bool OnImportComplete { get; set; }
        public bool OnAlbumDelete { get; set; }
        public bool OnDownloadFailure { get; set; }
        public bool OnTrackRetag { get; set; }
        public bool SupportsOnGrab { get; set; }
        public bool SupportsOnDownload { get; set; }
        public bool SupportsOnUpgrade { get; set; }
        public bool SupportsOnRename { get; set; }
        public bool SupportsOnMovieAdded { get; set; }
        public bool SupportsOnMovieDelete { get; set; }
        public bool SupportsOnMovieFileDelete { get; set; }
        public bool SupportsOnMovieFileDeleteForUpgrade { get; set; }
        public bool SupportsOnHealthIssue { get; set; }
        public bool SupportsOnHealthRestored { get; set; }
        public bool SupportsOnApplicationUpdate { get; set; }
        public bool SupportsOnManualInteractionRequired { get; set; }
        public bool SupportsOnImportComplete { get; set; }
        public bool SupportsOnAlbumDelete { get; set; }
        public bool SupportsOnDownloadFailure { get; set; }
        public bool SupportsOnTrackRetag { get; set; }
        public string TestCommand { get; set; }
    }

    public class NotificationResourceMapper : ProviderResourceMapper<NotificationResource, NotificationDefinition>
    {
        public override NotificationResource ToResource(NotificationDefinition definition)
        {
            if (definition == null)
            {
                return default(NotificationResource);
            }

            var resource = base.ToResource(definition);

            resource.HygieneEvents = definition.HygieneEvents ?? new List<string>();
            resource.SupportsOnHygiene = definition.SupportsOnHygiene;
            resource.OnGrab = definition.OnGrab;
            resource.OnDownload = definition.OnDownload;
            resource.OnUpgrade = definition.OnUpgrade;
            resource.OnRename = definition.OnRename;
            resource.OnMovieAdded = definition.OnMovieAdded;
            resource.OnMovieDelete = definition.OnMovieDelete;
            resource.OnMovieFileDelete = definition.OnMovieFileDelete;
            resource.OnMovieFileDeleteForUpgrade = definition.OnMovieFileDeleteForUpgrade;
            resource.OnHealthIssue = definition.OnHealthIssue;
            resource.IncludeHealthWarnings = definition.IncludeHealthWarnings;
            resource.OnHealthRestored = definition.OnHealthRestored;
            resource.OnApplicationUpdate = definition.OnApplicationUpdate;
            resource.OnManualInteractionRequired = definition.OnManualInteractionRequired;
            resource.OnImportComplete = definition.OnImportComplete;
            resource.OnAlbumDelete = definition.OnAlbumDelete;
            resource.OnDownloadFailure = definition.OnDownloadFailure;
            resource.OnTrackRetag = definition.OnTrackRetag;
            resource.SupportsOnGrab = definition.SupportsOnGrab;
            resource.SupportsOnDownload = definition.SupportsOnDownload;
            resource.SupportsOnUpgrade = definition.SupportsOnUpgrade;
            resource.SupportsOnRename = definition.SupportsOnRename;
            resource.SupportsOnMovieAdded = definition.SupportsOnMovieAdded;
            resource.SupportsOnMovieDelete = definition.SupportsOnMovieDelete;
            resource.SupportsOnMovieFileDelete = definition.SupportsOnMovieFileDelete;
            resource.SupportsOnMovieFileDeleteForUpgrade = definition.SupportsOnMovieFileDeleteForUpgrade;
            resource.SupportsOnHealthIssue = definition.SupportsOnHealthIssue;
            resource.SupportsOnHealthRestored = definition.SupportsOnHealthRestored;
            resource.SupportsOnApplicationUpdate = definition.SupportsOnApplicationUpdate;
            resource.SupportsOnManualInteractionRequired = definition.SupportsOnManualInteractionRequired;
            resource.SupportsOnImportComplete = definition.SupportsOnImportComplete;
            resource.SupportsOnAlbumDelete = definition.SupportsOnAlbumDelete;
            resource.SupportsOnDownloadFailure = definition.SupportsOnDownloadFailure;
            resource.SupportsOnTrackRetag = definition.SupportsOnTrackRetag;

            return resource;
        }

        public override NotificationDefinition ToModel(NotificationResource resource, NotificationDefinition existingDefinition)
        {
            if (resource == null)
            {
                return default(NotificationDefinition);
            }

            var definition = base.ToModel(resource, existingDefinition);

            if (resource.HygieneEvents?.Count > 30 || resource.HygieneEvents?.Exists(item => !NzbDrone.Core.Hygiene.HygieneEventTypes.Labels.ContainsKey(item)) == true)
            {
                throw new Radarr.Http.REST.BadRequestException("Unknown Hygiene notification event.");
            }

            definition.HygieneEvents = resource.HygieneEvents ?? new List<string>();
            if (definition.HygieneEvents.Count > 0 && definition.Settings is NzbDrone.Core.Notifications.Notifiarr.NotifiarrSettings notifiarr &&
                !NzbDrone.Core.Notifications.Notifiarr.NotifiarrSettings.ValidChannel(notifiarr.HygieneChannelId))
            {
                throw new Radarr.Http.REST.BadRequestException("A Notifiarr Passthrough Discord channel ID is required for Hygiene events.");
            }

            definition.OnGrab = resource.OnGrab;
            definition.OnDownload = resource.OnDownload;
            definition.OnUpgrade = resource.OnUpgrade;
            definition.OnRename = resource.OnRename;
            definition.OnMovieAdded = resource.OnMovieAdded;
            definition.OnMovieDelete = resource.OnMovieDelete;
            definition.OnMovieFileDelete = resource.OnMovieFileDelete;
            definition.OnMovieFileDeleteForUpgrade = resource.OnMovieFileDeleteForUpgrade;
            definition.OnHealthIssue = resource.OnHealthIssue;
            definition.IncludeHealthWarnings = resource.IncludeHealthWarnings;
            definition.OnHealthRestored = resource.OnHealthRestored;
            definition.OnApplicationUpdate = resource.OnApplicationUpdate;
            definition.OnManualInteractionRequired = resource.OnManualInteractionRequired;
            definition.OnImportComplete = resource.OnImportComplete;
            definition.OnAlbumDelete = resource.OnAlbumDelete;
            definition.OnDownloadFailure = resource.OnDownloadFailure;
            definition.OnTrackRetag = resource.OnTrackRetag;
            definition.SupportsOnGrab = resource.SupportsOnGrab;
            definition.SupportsOnDownload = resource.SupportsOnDownload;
            definition.SupportsOnUpgrade = resource.SupportsOnUpgrade;
            definition.SupportsOnRename = resource.SupportsOnRename;
            definition.SupportsOnMovieAdded = resource.SupportsOnMovieAdded;
            definition.SupportsOnMovieDelete = resource.SupportsOnMovieDelete;
            definition.SupportsOnMovieFileDelete = resource.SupportsOnMovieFileDelete;
            definition.SupportsOnMovieFileDeleteForUpgrade = resource.SupportsOnMovieFileDeleteForUpgrade;
            definition.SupportsOnHealthIssue = resource.SupportsOnHealthIssue;
            definition.SupportsOnHealthRestored = resource.SupportsOnHealthRestored;
            definition.SupportsOnApplicationUpdate = resource.SupportsOnApplicationUpdate;
            definition.SupportsOnManualInteractionRequired = resource.SupportsOnManualInteractionRequired;
            definition.SupportsOnImportComplete = resource.SupportsOnImportComplete;
            definition.SupportsOnAlbumDelete = resource.SupportsOnAlbumDelete;
            definition.SupportsOnDownloadFailure = resource.SupportsOnDownloadFailure;
            definition.SupportsOnTrackRetag = resource.SupportsOnTrackRetag;

            return definition;
        }
    }
}
