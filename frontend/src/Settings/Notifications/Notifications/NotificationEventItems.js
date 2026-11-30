import PropTypes from 'prop-types';
import React from 'react';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormInputHelpText from 'Components/Form/FormInputHelpText';
import FormLabel from 'Components/Form/FormLabel';
import { inputTypes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import styles from './NotificationEventItems.css';

function NotificationEventItems(props) {
  const {
    item,
    onInputChange
  } = props;

  const {
    hygieneEvents,
    supportsOnHygiene,
    onGrab,
    onDownload,
    onUpgrade,
    onRename,
    onMovieAdded,
    onMovieDelete,
    onMovieFileDelete,
    onMovieFileDeleteForUpgrade,
    onHealthIssue,
    onHealthRestored,
    onApplicationUpdate,
    onManualInteractionRequired,
    onImportComplete,
    onAlbumDelete,
    onDownloadFailure,
    onTrackRetag,
    supportsOnGrab,
    supportsOnDownload,
    supportsOnUpgrade,
    supportsOnRename,
    supportsOnMovieAdded,
    supportsOnMovieDelete,
    supportsOnMovieFileDelete,
    supportsOnMovieFileDeleteForUpgrade,
    supportsOnApplicationUpdate,
    supportsOnManualInteractionRequired,
    supportsOnImportComplete,
    supportsOnAlbumDelete,
    supportsOnDownloadFailure,
    supportsOnTrackRetag,
    supportsOnHealthIssue,
    supportsOnHealthRestored,
    includeHealthWarnings
  } = item;

  return (
    <FormGroup>
      <FormLabel component="div">{translate('NotificationTriggers')}</FormLabel>
      <div>
        <FormInputHelpText
          text={translate('NotificationTriggersHelpText')}
          link="https://github.com/SixtyAteWhiskey/plattarr/blob/develop/docs/first-run.md"
        />
        <FormLabel name="hygieneEvents">Hygiene events</FormLabel>
        <FormInputGroup
          type={inputTypes.SELECT}
          name="hygieneEvents"
          id="hygieneEvents"
          helpText="Choose which Hygiene events this provider receives. These summarize system activity across all media; media tags do not filter them. No paths, client addresses, or download hashes are sent."
          isDisabled={!supportsOnHygiene?.value}
          values={[
            { key: 'FailedImportStrike', value: 'Failed import strike' },
            { key: 'StalledStrike', value: 'Stalled strike' },
            { key: 'SlowSpeedStrike', value: 'Slow download strike' },
            { key: 'SlowTimeStrike', value: 'Download time limit strike' },
            { key: 'DownloadingMetadataStrike', value: 'Metadata strike' },
            { key: 'ErroredStrike', value: 'Errored download strike' },
            { key: 'WarningStrike', value: 'Warning strike' },
            { key: 'UnstableStrike', value: 'Repeated slow or stalled strike' },
            { key: 'DeadTorrentStrike', value: 'Dead tracker strike' },
            { key: 'StrikeReset', value: 'Download recovered' },
            { key: 'ResumeRequested', value: 'Resume requested' },
            { key: 'ResumeFailed', value: 'Resume failed' },
            { key: 'QueueItemDeleted', value: 'Queue download removed' },
            { key: 'DownloadCleaned', value: 'Completed download removed' },
            { key: 'DownloadStopped', value: 'Torrent stopped' },
            { key: 'CategoryChanged', value: 'Category or tag changed' },
            { key: 'FilesSkipped', value: 'Blocked files skipped' },
            { key: 'OrphanQuarantined', value: 'Orphan quarantined' },
            { key: 'OrphanRestored', value: 'Quarantine restored' },
            { key: 'OrphanPurged', value: 'Quarantine purged' },
            { key: 'SearchTriggered', value: 'Search started' },
            { key: 'SearchCompleted', value: 'Search completed' },
            { key: 'SearchFailed', value: 'Search failed' },
            { key: 'SearchItemGrabbed', value: 'Search grabbed a release' },
            { key: 'ForceImported', value: 'Guarded import confirmed' },
            { key: 'SeekerCycleCompleted', value: 'Search cycle completed' }
          ]}
          {...hygieneEvents}
          value={hygieneEvents?.value ?? []}
          onChange={onInputChange}
        />
        <div className={styles.events}>
          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onGrab"
              helpText={translate('OnGrab')}
              isDisabled={!supportsOnGrab.value}
              {...onGrab}
              onChange={onInputChange}
              id="onGrab"
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onDownload"
              helpText={translate('OnFileImport')}
              isDisabled={!supportsOnDownload.value}
              {...onDownload}
              onChange={onInputChange}
            />
          </div>

          {
            onDownload.value &&
              <div>
                <FormInputGroup
                  type={inputTypes.CHECK}
                  name="onUpgrade"
                  helpText={translate('OnFileUpgrade')}
                  isDisabled={!supportsOnUpgrade.value}
                  {...onUpgrade}
                  onChange={onInputChange}
                />
              </div>
          }

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onRename"
              helpText={translate('OnRename')}
              isDisabled={!supportsOnRename.value}
              {...onRename}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onMovieAdded"
              helpText={translate('OnMediaAdded')}
              isDisabled={!supportsOnMovieAdded.value}
              {...onMovieAdded}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onMovieDelete"
              helpText={translate('OnMediaDelete')}
              isDisabled={!supportsOnMovieDelete.value}
              {...onMovieDelete}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onMovieFileDelete"
              helpText={translate('OnMediaFileDelete')}
              isDisabled={!supportsOnMovieFileDelete.value}
              {...onMovieFileDelete}
              onChange={onInputChange}
            />
          </div>

          {
            onMovieFileDelete.value &&
              <div>
                <FormInputGroup
                  type={inputTypes.CHECK}
                  name="onMovieFileDeleteForUpgrade"
                  helpText={translate('OnMediaFileDeleteForUpgrade')}
                  isDisabled={!supportsOnMovieFileDeleteForUpgrade.value}
                  {...onMovieFileDeleteForUpgrade}
                  onChange={onInputChange}
                />
              </div>
          }

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onHealthIssue"
              helpText={translate('OnHealthIssue')}
              isDisabled={!supportsOnHealthIssue.value}
              {...onHealthIssue}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onHealthRestored"
              helpText={translate('OnHealthRestored')}
              isDisabled={!supportsOnHealthRestored.value}
              {...onHealthRestored}
              onChange={onInputChange}
            />
          </div>

          {
            (onHealthIssue.value || onHealthRestored.value) &&
              <div>
                <FormInputGroup
                  type={inputTypes.CHECK}
                  name="includeHealthWarnings"
                  helpText={translate('IncludeHealthWarnings')}
                  isDisabled={!supportsOnHealthIssue.value}
                  {...includeHealthWarnings}
                  onChange={onInputChange}
                />
              </div>
          }

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onApplicationUpdate"
              helpText={translate('OnApplicationUpdate')}
              isDisabled={!supportsOnApplicationUpdate.value}
              {...onApplicationUpdate}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onManualInteractionRequired"
              helpText={translate('OnManualInteractionRequired')}
              isDisabled={!supportsOnManualInteractionRequired.value}
              {...onManualInteractionRequired}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onImportComplete"
              helpText={translate('OnImportComplete')}
              isDisabled={!supportsOnImportComplete.value}
              {...onImportComplete}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onAlbumDelete"
              helpText={translate('OnAlbumDelete')}
              isDisabled={!supportsOnAlbumDelete.value}
              {...onAlbumDelete}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onDownloadFailure"
              helpText={translate('OnDownloadFailure')}
              isDisabled={!supportsOnDownloadFailure.value}
              {...onDownloadFailure}
              onChange={onInputChange}
            />
          </div>

          <div>
            <FormInputGroup
              type={inputTypes.CHECK}
              name="onTrackRetag"
              helpText={translate('OnTrackRetag')}
              isDisabled={!supportsOnTrackRetag.value}
              {...onTrackRetag}
              onChange={onInputChange}
            />
          </div>
        </div>
      </div>
    </FormGroup>
  );
}

NotificationEventItems.propTypes = {
  item: PropTypes.object.isRequired,
  onInputChange: PropTypes.func.isRequired
};

export default NotificationEventItems;
