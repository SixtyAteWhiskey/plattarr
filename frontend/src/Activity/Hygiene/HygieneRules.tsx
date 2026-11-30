import React, { FormEvent, useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import { Cluster, Stack } from 'Components/Layout';
import Button from 'Components/Link/Button';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import { StatusBadge } from 'Components/Status';
import Surface from 'Components/Surface';
import { Heading, Text } from 'Components/Typography';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { icons } from 'Helpers/Props';
import fetchJson, { apiRoot } from 'Utilities/Fetch/fetchJson';
import styles from './Hygiene.css';

export interface HygieneRule {
  id: number;
  name: string;
  priority: number;
  appliesTo: string;
  reasonCode: string;
  mediaKind: number;
  downloadClientId: number;
  enabled: boolean;
  warningCleanupEnabled: boolean;
  deleteFilesOnFailure: boolean;
  searchForReplacement: boolean;
  strikeLimit: number;
  strikeIntervalMinutes: number;
  minimumDownloadRateKiBps: number;
  ignoredDownloads: string | null;
  failedImportPatternMode: string;
  failedImportPatterns: string | null;
  minimumCompletionPercent: number;
  maximumCompletionPercent: number;
  minimumTorrentSizeBytes: number;
  maximumTorrentSizeBytes: number;
  maximumDownloadHours: number;
  ignoreWhileAlternateSpeedActive: boolean;
  torrentPrivacyScope: string;
  resetStrikesOnProgress: boolean;
  minimumProgressToResetBytes: number;
  privateTorrentAction: string;
  changeCategoryInsteadOfRemoval: boolean;
  forceImportEnabled: boolean;
  forceImportMaxTries: number;
}

export interface DownloadClient {
  id: number;
  name: string;
}

interface HygieneRuleAssessment {
  ruleId: number | null;
  strikes: number;
  eligible: boolean;
  unstableRuleId?: number;
  unstableStrikes?: number;
}

export const reasonOptions = [
  { value: 'client-failed', label: 'Client failed' },
  { value: 'import-blocked', label: 'Import blocked' },
  { value: 'download-warning', label: 'Download warning' },
  { value: 'download-stalled', label: 'Download stalled' },
  { value: 'download-metadata', label: 'Downloading metadata' },
  { value: 'download-slow', label: 'Slow download' },
  { value: 'download-unstable', label: 'Repeated slow or stalled' },
];

const kindOptions = [
  { value: 0, label: 'All media' },
  { value: 1, label: 'Movies' },
  { value: 2, label: 'TV' },
  { value: 3, label: 'Music' },
];

async function writeRule(
  method: 'POST' | 'PUT' | 'DELETE',
  path: string,
  body?: HygieneRule
) {
  return fetchJson<HygieneRule, HygieneRule>({
    method,
    path: apiRoot + path,
    headers: { 'X-Api-Key': window.Radarr.apiKey },
    body,
  });
}

interface EditorProps {
  rule: HygieneRule;
  clients: DownloadClient[];
  assessments?: HygieneRuleAssessment[];
  isEditing: boolean;
  onEdit: (id: number) => void;
  onClose: () => void;
  onSaved: () => void;
}

function HygieneRuleEditor({
  rule,
  clients,
  assessments,
  isEditing,
  onEdit,
  onClose,
  onSaved,
}: EditorProps) {
  const [draft, setDraft] = useState(rule);
  const [error, setError] = useState<string>();
  const [isSaving, setIsSaving] = useState(false);

  const handleEdit = useCallback(() => {
    setDraft(rule);
    setError(undefined);
    onEdit(rule.id);
  }, [rule, onEdit]);

  const handleIdentityChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => {
      const { name, value } = event.target;
      setDraft((current) => ({
        ...current,
        [name]: name === 'priority' ? Number(value) : value,
      }));
    },
    []
  );
  const appliesToLabel =
    { new: 'New downloads', upgrade: 'Upgrades', all: 'All downloads' }[
      rule.appliesTo ?? 'all'
    ] ?? 'All downloads';
  const supportsDownloadType =
    draft.mediaKind === 0 || draft.mediaKind === 1 || draft.mediaKind === 2;

  const handleEnabledChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      const checked = event.target.checked;
      setDraft((current) => ({ ...current, enabled: checked }));
    },
    []
  );

  const handleWarningCleanupChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      const checked = event.target.checked;
      setDraft((current) => ({
        ...current,
        warningCleanupEnabled: checked,
      }));
    },
    []
  );

  const handleDeleteFilesChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      const checked = event.target.checked;
      setDraft((current) => ({
        ...current,
        deleteFilesOnFailure: checked,
      }));
    },
    []
  );

  const handleSearchChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      const checked = event.target.checked;
      setDraft((current) => ({
        ...current,
        searchForReplacement: checked,
      }));
    },
    []
  );

  const handlePrivateActionChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setDraft((current) => ({
        ...current,
        privateTorrentAction: event.target.value,
      }));
    },
    []
  );

  const handlePrivacyScopeChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setDraft((current) => ({
        ...current,
        torrentPrivacyScope: event.target.value,
      }));
    },
    []
  );

  const handleResetOnProgressChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        resetStrikesOnProgress: event.target.checked,
      }));
    },
    []
  );

  const handleMinimumProgressChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        minimumProgressToResetBytes: Number(event.target.value),
      }));
    },
    []
  );

  const handleCategoryChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        changeCategoryInsteadOfRemoval: event.target.checked,
      }));
    },
    []
  );

  const handleForceImportChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        forceImportEnabled: event.target.checked,
      }));
    },
    []
  );

  const handleForceImportTriesChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        forceImportMaxTries: Number(event.target.value),
      }));
    },
    []
  );

  const handleLimitChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        strikeLimit: Number(event.target.value),
      }));
    },
    []
  );

  const handleIntervalChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        strikeIntervalMinutes: Number(event.target.value),
      }));
    },
    []
  );

  const handleMinimumRateChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        minimumDownloadRateKiBps: Number(event.target.value),
      }));
    },
    []
  );

  const handleMaximumHoursChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        maximumDownloadHours: Number(event.target.value),
      }));
    },
    []
  );

  const handleIgnoredDownloadsChange = useCallback(
    (event: React.ChangeEvent<HTMLTextAreaElement>) => {
      setDraft((current) => ({
        ...current,
        ignoredDownloads: event.target.value,
      }));
    },
    []
  );

  const handlePatternModeChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setDraft((current) => ({
        ...current,
        failedImportPatternMode: event.target.value,
      }));
    },
    []
  );

  const handlePatternsChange = useCallback(
    (event: React.ChangeEvent<HTMLTextAreaElement>) => {
      setDraft((current) => ({
        ...current,
        failedImportPatterns: event.target.value,
      }));
    },
    []
  );

  const handleMinimumCompletionChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        minimumCompletionPercent: Number(event.target.value),
      }));
    },
    []
  );

  const handleMaximumCompletionChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        maximumCompletionPercent: Number(event.target.value),
      }));
    },
    []
  );

  const handleMinimumSizeChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        minimumTorrentSizeBytes: Number(event.target.value),
      }));
    },
    []
  );

  const handleMaximumSizeChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        maximumTorrentSizeBytes: Number(event.target.value),
      }));
    },
    []
  );

  const handleAlternateSpeedChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDraft((current) => ({
        ...current,
        ignoreWhileAlternateSpeedActive: event.target.checked,
      }));
    },
    []
  );

  const handleSave = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      setIsSaving(true);
      setError(undefined);

      try {
        await writeRule('PUT', `/hygiene/rule/${draft.id}`, draft);
        onSaved();
        onClose();
      } catch {
        setError(
          'Unable to save this rule. Check the thresholds and try again.'
        );
      } finally {
        setIsSaving(false);
      }
    },
    [draft, onSaved, onClose]
  );

  const handleDelete = useCallback(async () => {
    setIsSaving(true);
    setError(undefined);

    try {
      await writeRule('DELETE', `/hygiene/rule/${draft.id}`);
      onSaved();
      onClose();
    } catch {
      setError('Unable to delete this rule.');
    } finally {
      setIsSaving(false);
    }
  }, [draft.id, onSaved, onClose]);

  const kind = kindOptions.find(
    (option) => option.value === draft.mediaKind
  )?.label;
  const reason = reasonOptions.find(
    (option) => option.value === draft.reasonCode
  )?.label;
  const client = clients.find(
    (item) => item.id === draft.downloadClientId
  )?.name;
  const matchingAssessments = assessments?.filter(
    (assessment) =>
      assessment.ruleId === draft.id || assessment.unstableRuleId === draft.id
  );
  const atThresholdCount = matchingAssessments?.filter((assessment) =>
    draft.reasonCode === 'download-unstable'
      ? (assessment.unstableStrikes ?? 0) >= rule.strikeLimit
      : assessment.ruleId === draft.id && assessment.eligible
  ).length;
  let cleanupSummary = rule.deleteFilesOnFailure
    ? 'Delete files on removal'
    : 'Keep files on removal';

  if (rule.reasonCode === 'download-warning' && !rule.warningCleanupEnabled) {
    cleanupSummary = 'Monitor only';
  }

  const replacementSummary = rule.searchForReplacement
    ? 'Search for replacement'
    : 'No replacement search';

  return (
    <Surface
      component="article"
      padding="medium"
      variant="subtle"
      aria-labelledby={`hygiene-rule-${draft.id}-heading`}
    >
      <Stack gap="medium">
        <Stack gap="small">
          <Cluster
            align="start"
            collapseOnSmall={true}
            gap="medium"
            justify="between"
          >
            <Stack gap="xSmall">
              <Heading id={`hygiene-rule-${draft.id}-heading`} level={3}>
                {rule.name || reason || draft.reasonCode}
              </Heading>
              <Text size="small" tone="secondary">
                {kind || 'Unknown media'} · {client || 'All clients'}
                {' · '}
                {reason} · Order {rule.priority ?? 0}
                {' · '}
                {appliesToLabel}
              </Text>
            </Stack>
            <Cluster align="center" gap="small">
              {isEditing ? null : (
                <StatusBadge
                  icon={rule.enabled ? icons.CHECK_CIRCLE : icons.BAN}
                  label={rule.enabled ? 'Monitoring' : 'Off'}
                  tone={rule.enabled ? 'monitor' : 'neutral'}
                />
              )}
              <Button
                type="button"
                isDisabled={isSaving}
                onPress={isEditing ? onClose : handleEdit}
              >
                {isEditing ? 'Close' : 'Edit rule'}
              </Button>
            </Cluster>
          </Cluster>
          {isEditing ? null : (
            <Text size="small" tone="secondary">
              {rule.strikeLimit} strikes · {rule.strikeIntervalMinutes} min
              apart
              {' · '}
              {cleanupSummary}
              {cleanupSummary === 'Monitor only'
                ? ''
                : ` · ${replacementSummary}`}
            </Text>
          )}
        </Stack>

        {isEditing ? (
          <form className={styles.ruleEditorForm} onSubmit={handleSave}>
            <section className={styles.ruleGroup}>
              <Heading level={4}>Monitoring</Heading>
              <div className={styles.ruleFieldGrid}>
                <label className={styles.formField}>
                  <span>Rule name</span>
                  <input
                    className={styles.formControl}
                    maxLength={100}
                    value={draft.name ?? ''}
                    name="name"
                    onChange={handleIdentityChange}
                  />
                </label>
                <label className={styles.formField}>
                  <span>Order (lower runs first)</span>
                  <input
                    className={styles.formControl}
                    type="number"
                    min={0}
                    max={10000}
                    value={draft.priority ?? 0}
                    name="priority"
                    onChange={handleIdentityChange}
                  />
                </label>
                {[
                  'download-stalled',
                  'download-slow',
                  'download-unstable',
                ].includes(draft.reasonCode) ? (
                  <label className={styles.formField}>
                    <span>Applies to</span>
                    <select
                      className={styles.formControl}
                      value={draft.appliesTo ?? 'all'}
                      name="appliesTo"
                      onChange={handleIdentityChange}
                    >
                      <option value="all">All downloads</option>
                      {supportsDownloadType ? (
                        <option value="new">
                          New downloads (no existing files)
                        </option>
                      ) : null}
                      {supportsDownloadType ? (
                        <option value="upgrade">
                          Upgrades (every item has a file)
                        </option>
                      ) : null}
                    </select>
                    <span className={styles.fieldHint}>
                      Mixed episode packs, Music, and unmatched downloads use
                      All rules.
                    </span>
                  </label>
                ) : null}
              </div>
              <label className={styles.checkboxField}>
                <input
                  id={`hygiene-rule-${draft.id}-enabled`}
                  className={styles.checkbox}
                  type="checkbox"
                  checked={draft.enabled}
                  onChange={handleEnabledChange}
                />
                <span>Monitor matching downloads</span>
              </label>
            </section>
            <section className={styles.ruleGroup}>
              <Heading level={4}>Cleanup options</Heading>

              {draft.reasonCode === 'download-warning' ? (
                <label className={styles.checkboxField}>
                  <input
                    className={styles.checkbox}
                    type="checkbox"
                    checked={draft.warningCleanupEnabled}
                    onChange={handleWarningCleanupChange}
                  />
                  <span>Allow cleanup for warnings</span>
                </label>
              ) : null}
              <label className={styles.checkboxField}>
                <input
                  id={`hygiene-rule-${draft.id}-delete-files`}
                  className={styles.checkbox}
                  type="checkbox"
                  checked={draft.deleteFilesOnFailure}
                  onChange={handleDeleteFilesChange}
                />
                <span>Delete downloaded files during cleanup</span>
              </label>
              <label className={styles.checkboxField}>
                <input
                  id={`hygiene-rule-${draft.id}-search`}
                  className={styles.checkbox}
                  type="checkbox"
                  checked={draft.searchForReplacement}
                  onChange={handleSearchChange}
                />
                <span>Search for a replacement after cleanup</span>
              </label>

              {draft.reasonCode === 'download-warning' &&
              draft.warningCleanupEnabled ? (
                <Text size="small" tone="secondary">
                  Existing strikes count. Cleanup could run on the next refresh.
                </Text>
              ) : null}

              {draft.deleteFilesOnFailure ? (
                <Text size="small" tone="secondary">
                  Files deleted by cleanup cannot be recovered.
                </Text>
              ) : null}

              <details className={styles.ruleDetails}>
                <summary>How cleanup works</summary>
                <div className={styles.ruleAdvanced}>
                  <Text size="small" tone="secondary">
                    Cleanup removes the download from the client. It also needs
                    Automatic actions enabled above. Replacement searches use
                    your failed-download settings.
                  </Text>
                </div>
              </details>

              <details className={styles.ruleDetails}>
                <summary>Torrent actions</summary>
                <div className={styles.ruleAdvanced}>
                  <label className={styles.formField}>
                    <span>Private torrents</span>
                    <select
                      className={styles.formControl}
                      value={draft.privateTorrentAction ?? 'hold'}
                      onChange={handlePrivateActionChange}
                    >
                      <option value="hold">Hold for manual review</option>
                      <option value="category">
                        Move to post-import category
                      </option>
                      <option value="keep">
                        Keep in client, blocklist and replace
                      </option>
                      <option value="remove">Remove from client</option>
                    </select>
                  </label>
                  <label className={styles.checkboxField}>
                    <input
                      className={styles.checkbox}
                      type="checkbox"
                      checked={draft.changeCategoryInsteadOfRemoval}
                      onChange={handleCategoryChange}
                    />
                    <span>
                      Move public torrents to the post-import category
                    </span>
                  </label>
                  <Text size="small" tone="secondary">
                    Unverified torrents are always held. Removing private
                    torrents may affect seeding. Category changes need a
                    post-import category on the client.
                  </Text>
                </div>
              </details>
            </section>
            <section className={styles.ruleGroup}>
              <Heading level={4}>When to act</Heading>
              <div className={styles.ruleFieldGrid}>
                <label className={styles.formField}>
                  <span>Strikes required</span>
                  <input
                    id={`hygiene-rule-${draft.id}-strike-limit`}
                    className={styles.formControl}
                    type="number"
                    min="3"
                    max="100"
                    value={draft.strikeLimit}
                    onChange={handleLimitChange}
                  />
                </label>

                <label className={styles.formField}>
                  <span>Minutes between strikes</span>
                  <input
                    id={`hygiene-rule-${draft.id}-strike-interval`}
                    className={styles.formControl}
                    type="number"
                    min="1"
                    max="1440"
                    value={draft.strikeIntervalMinutes}
                    onChange={handleIntervalChange}
                  />
                </label>

                {draft.reasonCode === 'download-slow' ? (
                  <>
                    <label className={styles.formField}>
                      <span>Treat speeds below (KiB/s) as slow</span>
                      <input
                        id={`hygiene-rule-${draft.id}-minimum-rate`}
                        className={styles.formControl}
                        type="number"
                        min="0"
                        max="1048576"
                        value={draft.minimumDownloadRateKiBps}
                        onChange={handleMinimumRateChange}
                      />
                    </label>
                    <label className={styles.formField}>
                      <span>Or after this many hours (0 disables)</span>
                      <input
                        className={styles.formControl}
                        type="number"
                        min="0"
                        max="8760"
                        value={draft.maximumDownloadHours}
                        onChange={handleMaximumHoursChange}
                      />
                    </label>
                  </>
                ) : null}
              </div>
            </section>
            <details className={styles.ruleDetails}>
              <summary>Matching and safeguards</summary>
              <div className={styles.ruleAdvanced}>
                <label className={styles.formField}>
                  <span>Ignored downloads</span>
                  <textarea
                    className={styles.formControl}
                    value={draft.ignoredDownloads ?? ''}
                    onChange={handleIgnoredDownloadsChange}
                  />
                  <span className={styles.fieldHint}>
                    One hash, category, tag, tracker domain, or client name per
                    line.
                  </span>
                </label>

                {draft.reasonCode === 'import-blocked' ? (
                  <>
                    <label className={styles.checkboxField}>
                      <input
                        className={styles.checkbox}
                        type="checkbox"
                        checked={draft.forceImportEnabled}
                        onChange={handleForceImportChange}
                      />
                      <span>
                        Try guarded force import before collecting strikes
                      </span>
                    </label>
                    {draft.forceImportEnabled ? (
                      <label className={styles.formField}>
                        <span>Maximum force-import attempts</span>
                        <input
                          className={styles.formControl}
                          type="number"
                          min="1"
                          max="5000"
                          value={draft.forceImportMaxTries}
                          onChange={handleForceImportTriesChange}
                        />
                      </label>
                    ) : null}
                    <Text size="small" tone="secondary">
                      Supports tracked Movie, TV, and Music downloads. Movie and
                      TV files may have only the known ID-match or
                      uncertain-sample reasons; Music files must have no native
                      rejection. Every file must match the resolved media.
                      Private torrents also require the Safety setting. A queued
                      import is recorded separately from a confirmed import.
                    </Text>
                    <label className={styles.formField}>
                      <span>Failed-import reason filter</span>
                      <select
                        className={styles.formControl}
                        value={draft.failedImportPatternMode ?? 'all'}
                        onChange={handlePatternModeChange}
                      >
                        <option value="all">All reasons</option>
                        <option value="include">Only matching reasons</option>
                        <option value="exclude">Except matching reasons</option>
                      </select>
                    </label>
                    {draft.failedImportPatternMode === 'include' ||
                    draft.failedImportPatternMode === 'exclude' ? (
                      <label className={styles.formField}>
                        <span>
                          Reason phrases (one case-insensitive phrase per line)
                        </span>
                        <textarea
                          className={styles.formControl}
                          required={true}
                          value={draft.failedImportPatterns ?? ''}
                          onChange={handlePatternsChange}
                        />
                      </label>
                    ) : null}
                  </>
                ) : null}

                {[
                  'download-stalled',
                  'download-slow',
                  'download-unstable',
                ].includes(draft.reasonCode) ? (
                  <>
                    <label className={styles.formField}>
                      <span>Torrent privacy scope</span>
                      <select
                        className={styles.formControl}
                        value={draft.torrentPrivacyScope ?? 'all'}
                        onChange={handlePrivacyScopeChange}
                      >
                        <option value="all">Public and private torrents</option>
                        <option value="public">Public torrents only</option>
                        <option value="private">
                          Private and semi-private torrents only
                        </option>
                      </select>
                    </label>
                    <Text size="small" tone="secondary">
                      Privacy scoped rules do not match unverified torrents.
                    </Text>
                    <label className={styles.formField}>
                      <span>Minimum completion (%)</span>
                      <input
                        className={styles.formControl}
                        type="number"
                        min="0"
                        max="100"
                        value={draft.minimumCompletionPercent}
                        onChange={handleMinimumCompletionChange}
                      />
                    </label>
                    <label className={styles.formField}>
                      <span>Maximum completion (%)</span>
                      <input
                        className={styles.formControl}
                        type="number"
                        min="0"
                        max="100"
                        value={draft.maximumCompletionPercent}
                        onChange={handleMaximumCompletionChange}
                      />
                    </label>
                    <label className={styles.formField}>
                      <span>Minimum torrent size (bytes, 0 disables)</span>
                      <input
                        className={styles.formControl}
                        type="number"
                        min="0"
                        value={draft.minimumTorrentSizeBytes}
                        onChange={handleMinimumSizeChange}
                      />
                    </label>
                    <label className={styles.formField}>
                      <span>Maximum torrent size (bytes, 0 disables)</span>
                      <input
                        className={styles.formControl}
                        type="number"
                        min="0"
                        value={draft.maximumTorrentSizeBytes}
                        onChange={handleMaximumSizeChange}
                      />
                    </label>
                    {draft.reasonCode === 'download-stalled' ||
                    draft.reasonCode === 'download-slow' ? (
                      <>
                        <label className={styles.checkboxField}>
                          <input
                            className={styles.checkbox}
                            type="checkbox"
                            checked={draft.resetStrikesOnProgress}
                            onChange={handleResetOnProgressChange}
                          />
                          <span>
                            Reset strikes when the download makes progress
                          </span>
                        </label>
                        {draft.resetStrikesOnProgress ? (
                          <label className={styles.formField}>
                            <span>
                              Minimum progress to reset (bytes, 0 means any)
                            </span>
                            <input
                              className={styles.formControl}
                              type="number"
                              min="0"
                              value={draft.minimumProgressToResetBytes}
                              onChange={handleMinimumProgressChange}
                            />
                          </label>
                        ) : null}
                      </>
                    ) : null}
                    {draft.reasonCode === 'download-slow' ||
                    draft.reasonCode === 'download-unstable' ? (
                      <label className={styles.checkboxField}>
                        <input
                          className={styles.checkbox}
                          type="checkbox"
                          checked={draft.ignoreWhileAlternateSpeedActive}
                          onChange={handleAlternateSpeedChange}
                        />
                        <span>
                          Ignore slow signals while alternate speed limits are
                          active
                        </span>
                      </label>
                    ) : null}
                  </>
                ) : null}
              </div>
            </details>

            <Cluster
              className={styles.ruleActions}
              collapseOnSmall={true}
              gap="small"
            >
              <Button type="submit" kind="primary" isDisabled={isSaving}>
                Save
              </Button>
              <Button type="button" isDisabled={isSaving} onPress={onClose}>
                Cancel
              </Button>
              <Button
                type="button"
                kind="danger"
                isDisabled={isSaving}
                onPress={handleDelete}
              >
                Delete rule
              </Button>
            </Cluster>
          </form>
        ) : null}

        {!isEditing && matchingAssessments && matchingAssessments.length > 0 ? (
          <Text size="small" tone="secondary">
            {matchingAssessments.length} matching download
            {matchingAssessments.length === 1 ? '' : 's'}
            {rule.enabled && `; ${atThresholdCount} at the strike threshold`}.
          </Text>
        ) : null}

        {error ? (
          <Alert kind="danger" role="alert">
            {error}
          </Alert>
        ) : null}
      </Stack>
    </Surface>
  );
}

interface HygieneRulesProps {
  assessments?: HygieneRuleAssessment[];
  onChanged: () => void;
}

function HygieneRules({ assessments, onChanged }: HygieneRulesProps) {
  const rulesQuery = useApiQuery<HygieneRule[]>({ path: '/hygiene/rule' });
  const clientsQuery = useApiQuery<DownloadClient[]>({
    path: '/downloadclient',
  });
  const [reasonCode, setReasonCode] = useState('import-blocked');
  const [deleteFilesOnFailure, setDeleteFilesOnFailure] = useState(false);
  const [warningCleanupEnabled, setWarningCleanupEnabled] = useState(false);
  const [searchForReplacement, setSearchForReplacement] = useState(true);
  const [minimumDownloadRateKiBps, setMinimumDownloadRateKiBps] = useState(100);
  const [torrentPrivacyScope, setTorrentPrivacyScope] = useState('all');
  const [mediaKind, setMediaKind] = useState(0);
  const [downloadClientId, setDownloadClientId] = useState(0);
  const [error, setError] = useState<string>();
  const [isSaving, setIsSaving] = useState(false);
  const [createdRuleId, setCreatedRuleId] = useState<number>();
  const [editingRuleId, setEditingRuleId] = useState<number>();
  const [isCreateOpen, setIsCreateOpen] = useState(false);

  const handleCloseEditor = useCallback(() => {
    setEditingRuleId(undefined);
    setCreatedRuleId(undefined);
  }, []);

  const handleSaved = useCallback(() => {
    rulesQuery.refetch();
    onChanged();
  }, [rulesQuery, onChanged]);

  const handleOpenCreate = useCallback(() => {
    setError(undefined);
    setCreatedRuleId(undefined);
    setEditingRuleId(undefined);
    setIsCreateOpen(true);
  }, []);

  const handleCancelCreate = useCallback(() => {
    setError(undefined);
    setIsCreateOpen(false);
  }, []);

  const handleReasonChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setReasonCode(event.target.value);
      setDeleteFilesOnFailure(false);
      setWarningCleanupEnabled(false);
      setTorrentPrivacyScope('all');
    },
    []
  );

  const handleMinimumRateChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setMinimumDownloadRateKiBps(Number(event.target.value));
    },
    []
  );

  const handleNewPrivacyScopeChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setTorrentPrivacyScope(event.target.value);
    },
    []
  );

  const handleDeleteFilesChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setDeleteFilesOnFailure(event.target.checked);
    },
    []
  );

  const handleSearchChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setSearchForReplacement(event.target.checked);
    },
    []
  );

  const handleNewWarningCleanupChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setWarningCleanupEnabled(event.target.checked);
    },
    []
  );

  const handleKindChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setMediaKind(Number(event.target.value));
    },
    []
  );

  const handleClientChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setDownloadClientId(Number(event.target.value));
    },
    []
  );

  const handleCreate = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      setIsSaving(true);
      setError(undefined);
      setCreatedRuleId(undefined);

      try {
        const createdRule = await writeRule('POST', '/hygiene/rule', {
          id: 0,
          name: '',
          priority: Math.min(
            10000,
            Math.max(
              0,
              ...(rulesQuery.data ?? []).map((rule) => rule.priority ?? 0)
            ) + 10
          ),
          appliesTo: 'all',
          reasonCode,
          mediaKind,
          downloadClientId,
          enabled: false,
          warningCleanupEnabled:
            reasonCode === 'download-warning' && warningCleanupEnabled,
          deleteFilesOnFailure,
          searchForReplacement,
          strikeLimit: reasonCode === 'download-unstable' ? 12 : 3,
          strikeIntervalMinutes: 5,
          minimumDownloadRateKiBps:
            reasonCode === 'download-slow' ? minimumDownloadRateKiBps : 0,
          ignoredDownloads: null,
          failedImportPatternMode: 'all',
          failedImportPatterns: null,
          minimumCompletionPercent: 0,
          maximumCompletionPercent: 100,
          minimumTorrentSizeBytes: 0,
          maximumTorrentSizeBytes: 0,
          maximumDownloadHours: 0,
          ignoreWhileAlternateSpeedActive: true,
          torrentPrivacyScope,
          resetStrikesOnProgress: reasonCode !== 'download-slow',
          minimumProgressToResetBytes: 0,
          privateTorrentAction: 'hold',
          changeCategoryInsteadOfRemoval: false,
          forceImportEnabled: false,
          forceImportMaxTries: 3,
        });
        rulesQuery.refetch();
        setCreatedRuleId(createdRule.id);
        setEditingRuleId(createdRule.id);
        setIsCreateOpen(false);
        onChanged();
      } catch {
        setError(
          'Unable to create this rule. Check the scope and thresholds, then try again.'
        );
      } finally {
        setIsSaving(false);
      }
    },
    [
      reasonCode,
      warningCleanupEnabled,
      deleteFilesOnFailure,
      searchForReplacement,
      mediaKind,
      downloadClientId,
      minimumDownloadRateKiBps,
      torrentPrivacyScope,
      rulesQuery,
      onChanged,
    ]
  );

  return (
    <Surface elevation="low" padding="large">
      <Stack
        component="section"
        gap="large"
        aria-labelledby="hygiene-rules-heading"
      >
        <Stack gap="xSmall">
          <Cluster
            align="center"
            collapseOnSmall={true}
            gap="medium"
            justify="between"
          >
            <Heading id="hygiene-rules-heading" level={2}>
              Hygiene rules
            </Heading>
            {isCreateOpen ? null : (
              <Button kind="primary" onPress={handleOpenCreate}>
                Add rule
              </Button>
            )}
          </Cluster>
          <Text tone="secondary">
            Rules watch matching downloads. Cleanup can act after enough strikes
            when Automatic actions are on.
          </Text>
          <details className={styles.ruleDetails}>
            <summary>How rules work</summary>
            <div className={styles.ruleAdvanced}>
              <Text size="small" tone="secondary">
                Each rule matches a problem, media type, and download client.
                Specific media, client, and privacy scopes take precedence.
                Within the same scope, the first enabled rule matching the
                completion range and download type wins. Lower order numbers run
                first; ties use the oldest rule. Rules with other scopes do not
                bypass a scoped hold. Failed downloads are blocklisted when
                cleanup acts.
              </Text>
            </div>
          </details>
        </Stack>

        {rulesQuery.isLoading || clientsQuery.isLoading ? (
          <LoadingIndicator />
        ) : null}

        {rulesQuery.isError || clientsQuery.isError ? (
          <Alert kind="danger" role="alert">
            Unable to load Hygiene rules or download clients.
          </Alert>
        ) : null}

        <Stack gap="medium">
          {isCreateOpen ? (
            <Surface
              component="article"
              padding="medium"
              variant="subtle"
              aria-labelledby="hygiene-add-rule-heading"
            >
              <Stack gap="medium">
                <Heading id="hygiene-add-rule-heading" level={3}>
                  Add rule
                </Heading>

                <form className={styles.ruleForm} onSubmit={handleCreate}>
                  <label className={styles.formField}>
                    <span>Problem</span>
                    <select
                      id="hygiene-new-rule-reason"
                      className={styles.formControl}
                      value={reasonCode}
                      onChange={handleReasonChange}
                    >
                      {reasonOptions.map((option) => (
                        <option key={option.value} value={option.value}>
                          {option.label}
                        </option>
                      ))}
                    </select>
                  </label>

                  {reasonCode === 'download-unstable' ? (
                    <details className={styles.ruleDetails}>
                      <summary>About repeated slow or stalled</summary>
                      <div className={styles.ruleAdvanced}>
                        <Text size="small" tone="secondary">
                          Counts slow and stalled signals together, even if
                          speed briefly recovers. Slow detection uses a matching
                          Slow download rule’s speed threshold.
                        </Text>
                      </div>
                    </details>
                  ) : null}

                  {reasonCode === 'download-metadata' ? (
                    <details className={styles.ruleDetails}>
                      <summary>About metadata downloads</summary>
                      <div className={styles.ruleAdvanced}>
                        <Text size="small" tone="secondary">
                          Counts checks while qBittorrent fetches metadata. The
                          count resets when metadata arrives. Private and
                          unverified torrents remain held for review.
                        </Text>
                      </div>
                    </details>
                  ) : null}

                  {reasonCode === 'download-slow' ? (
                    <label className={styles.formField}>
                      <span>Treat speeds below (KiB/s) as slow</span>
                      <input
                        id="hygiene-new-rule-minimum-rate"
                        className={styles.formControl}
                        type="number"
                        min="1"
                        max="1048576"
                        required={true}
                        value={minimumDownloadRateKiBps}
                        onChange={handleMinimumRateChange}
                      />
                    </label>
                  ) : null}

                  {[
                    'download-stalled',
                    'download-slow',
                    'download-unstable',
                  ].includes(reasonCode) ? (
                    <label className={styles.formField}>
                      <span>Torrent privacy scope</span>
                      <select
                        className={styles.formControl}
                        value={torrentPrivacyScope}
                        onChange={handleNewPrivacyScopeChange}
                      >
                        <option value="all">Public and private torrents</option>
                        <option value="public">Public torrents only</option>
                        <option value="private">
                          Private and semi-private torrents only
                        </option>
                      </select>
                    </label>
                  ) : null}

                  <label className={styles.formField}>
                    <span>Media</span>
                    <select
                      id="hygiene-new-rule-media"
                      className={styles.formControl}
                      value={mediaKind}
                      onChange={handleKindChange}
                    >
                      {kindOptions.map((option) => (
                        <option key={option.value} value={option.value}>
                          {option.label}
                        </option>
                      ))}
                    </select>
                  </label>

                  <label className={styles.formField}>
                    <span>Download client</span>
                    <select
                      id="hygiene-new-rule-client"
                      className={styles.formControl}
                      value={downloadClientId}
                      onChange={handleClientChange}
                    >
                      <option value={0}>All clients</option>
                      {clientsQuery.data?.map((client) => (
                        <option key={client.id} value={client.id}>
                          {client.name}
                        </option>
                      ))}
                    </select>
                  </label>

                  {reasonCode === 'download-warning' ? (
                    <label className={styles.checkboxField}>
                      <input
                        className={styles.checkbox}
                        type="checkbox"
                        checked={warningCleanupEnabled}
                        onChange={handleNewWarningCleanupChange}
                      />
                      <span>Allow cleanup for warnings</span>
                    </label>
                  ) : null}
                  <label className={styles.checkboxField}>
                    <input
                      id="hygiene-new-rule-delete-files"
                      className={styles.checkbox}
                      type="checkbox"
                      checked={deleteFilesOnFailure}
                      onChange={handleDeleteFilesChange}
                    />
                    <span>Delete downloaded files during cleanup</span>
                  </label>
                  <label className={styles.checkboxField}>
                    <input
                      id="hygiene-new-rule-search"
                      className={styles.checkbox}
                      type="checkbox"
                      checked={searchForReplacement}
                      onChange={handleSearchChange}
                    />
                    <span>Search for a replacement after cleanup</span>
                  </label>

                  {deleteFilesOnFailure ? (
                    <Text size="small" tone="secondary">
                      Files deleted by cleanup cannot be recovered.
                    </Text>
                  ) : null}

                  <Cluster
                    className={styles.ruleActions}
                    collapseOnSmall={true}
                    gap="small"
                  >
                    <Button type="submit" kind="primary" isDisabled={isSaving}>
                      Add rule
                    </Button>
                    <Button
                      type="button"
                      isDisabled={isSaving}
                      onPress={handleCancelCreate}
                    >
                      Cancel
                    </Button>
                  </Cluster>
                </form>

                {error ? (
                  <Alert kind="danger" role="alert">
                    {error}
                  </Alert>
                ) : null}
              </Stack>
            </Surface>
          ) : null}

          {createdRuleId ? (
            <Alert role="status">
              Rule added. Monitoring starts off; enable it below when ready.
            </Alert>
          ) : null}

          {rulesQuery.data?.length === 0 ? (
            <Alert>No rules yet. Use Add rule above to start monitoring.</Alert>
          ) : null}

          {rulesQuery.data
            ?.slice()
            .sort((left, right) => right.id - left.id)
            .map((rule) => (
              <HygieneRuleEditor
                key={rule.id}
                rule={rule}
                clients={clientsQuery.data || []}
                assessments={assessments}
                isEditing={editingRuleId === rule.id}
                onEdit={setEditingRuleId}
                onClose={handleCloseEditor}
                onSaved={handleSaved}
              />
            ))}
        </Stack>
      </Stack>
    </Surface>
  );
}

export default HygieneRules;
