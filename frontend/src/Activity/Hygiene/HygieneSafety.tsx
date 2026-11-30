import React, { FormEvent, useCallback, useEffect, useState } from 'react';
import Alert from 'Components/Alert';
import { Stack } from 'Components/Layout';
import Button from 'Components/Link/Button';
import Surface from 'Components/Surface';
import { Heading, Text } from 'Components/Typography';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import fetchJson, { apiRoot } from 'Utilities/Fetch/fetchJson';
import styles from './Hygiene.css';

interface SafetySettings {
  connectivityCheckEnabled: boolean;
  connectivityCheckUrl: string;
  resumeErroredEnabled: boolean;
  connectivityUnavailable: boolean;
  processUnmappedQueueEnabled: boolean;
  importRescuePrivateEnabled: boolean;
}

function HygieneSafety() {
  const query = useApiQuery<SafetySettings>({ path: '/hygiene/safety' });
  const [draft, setDraft] = useState<SafetySettings>();
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string>();
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    if (query.data) {
      setDraft(query.data);
    }
  }, [query.data]);

  const handleChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      const { name, type, checked, value } = event.target;
      setDraft((current) =>
        current
          ? { ...current, [name]: type === 'checkbox' ? checked : value }
          : current
      );
      setSaved(false);
    },
    []
  );

  const handleSave = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      if (!draft) {
        return;
      }

      setSaving(true);
      setError(undefined);
      try {
        await fetchJson<SafetySettings, SafetySettings>({
          method: 'PUT',
          path: `${apiRoot}/hygiene/safety`,
          headers: { 'X-Api-Key': window.Radarr.apiKey },
          body: draft,
        });
        await query.refetch();
        setSaved(true);
      } catch {
        setError(
          'Unable to save safety settings. Use a public HTTP or HTTPS URL without credentials.'
        );
      } finally {
        setSaving(false);
      }
    },
    [draft, query]
  );

  return (
    <Surface elevation="low" padding="large">
      <Stack
        component="section"
        gap="medium"
        aria-labelledby="hygiene-safety-heading"
      >
        <Heading id="hygiene-safety-heading" level={2}>
          Safety and recovery
        </Heading>
        <Text tone="secondary">
          Pause cleanup during an Internet outage and give errored torrents a
          chance to recover.
        </Text>
        {query.isLoading ? <Alert>Loading safety settings.</Alert> : null}
        {query.isError ? (
          <Alert kind="danger" role="alert">
            Unable to load safety settings.
          </Alert>
        ) : null}
        {draft ? (
          <form onSubmit={handleSave}>
            <Stack gap="medium">
              <label className={styles.toggleLabel}>
                <input
                  className={styles.checkbox}
                  type="checkbox"
                  name="connectivityCheckEnabled"
                  checked={draft.connectivityCheckEnabled}
                  disabled={saving}
                  onChange={handleChange}
                />
                Check Internet access before cleanup
              </label>
              <label className={styles.formField}>
                Connectivity check URL
                <input
                  className={styles.formControl}
                  type="url"
                  name="connectivityCheckUrl"
                  value={draft.connectivityCheckUrl}
                  required={true}
                  maxLength={2048}
                  disabled={saving}
                  aria-describedby="hygiene-connectivity-help"
                  onChange={handleChange}
                />
              </label>
              <Text id="hygiene-connectivity-help" tone="secondary">
                Use a small public page that returns a successful response. A
                timeout, redirect, or failed response pauses strikes and cleanup
                until access recovers.
              </Text>
              {query.data?.connectivityCheckEnabled ? (
                <Alert
                  kind={
                    query.data.connectivityUnavailable ? 'warning' : 'success'
                  }
                >
                  {query.data.connectivityUnavailable
                    ? 'Connectivity check failed. Automatic cleanup is paused.'
                    : 'Connectivity check passed.'}
                </Alert>
              ) : null}
              <label className={styles.toggleLabel}>
                <input
                  className={styles.checkbox}
                  type="checkbox"
                  name="resumeErroredEnabled"
                  checked={draft.resumeErroredEnabled}
                  disabled={saving}
                  onChange={handleChange}
                />
                Try resuming errored torrents before removal
              </label>
              <Text tone="secondary">
                With automatic actions enabled, each new strike below the rule
                limit can request one resume. Ignored downloads and protected
                private torrents stay held. A later queue refresh confirms
                recovery.
              </Text>
              <label className={styles.toggleLabel}>
                <input
                  className={styles.checkbox}
                  type="checkbox"
                  name="processUnmappedQueueEnabled"
                  checked={draft.processUnmappedQueueEnabled}
                  disabled={saving}
                  onChange={handleChange}
                />
                Process queue downloads without a media match
              </label>
              <Text tone="secondary">
                Apply matching rules to client jobs in the queue even when their
                movie, episode, or album is unknown. Removal cannot blocklist a
                media release or search for a replacement. Unknown torrent
                privacy still holds the action.
              </Text>
              <label className={styles.toggleLabel}>
                <input
                  className={styles.checkbox}
                  type="checkbox"
                  name="importRescuePrivateEnabled"
                  checked={draft.importRescuePrivateEnabled}
                  disabled={saving}
                  onChange={handleChange}
                />
                Allow guarded import rescue for private torrents
              </label>
              <Text tone="secondary">
                Requires an enabled force-import rule. Native import controls
                keep seeding files in place. Unverified privacy, unrelated
                files, and unsafe import rejections still prevent rescue.
              </Text>
              {error ? (
                <Alert kind="danger" role="alert">
                  {error}
                </Alert>
              ) : null}
              {saved ? <Text role="status">Safety settings saved.</Text> : null}
              <Button type="submit" kind="primary" isDisabled={saving}>
                {saving ? 'Saving…' : 'Save safety settings'}
              </Button>
            </Stack>
          </form>
        ) : null}
      </Stack>
    </Surface>
  );
}

export default HygieneSafety;
