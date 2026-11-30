import React, { useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import { Cluster, Stack } from 'Components/Layout';
import Button from 'Components/Link/Button';
import Surface from 'Components/Surface';
import { Heading, Text } from 'Components/Typography';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import styles from './Hygiene.css';

interface ActivityEntry {
  id: number;
  eventType: string;
  reason?: string;
  mediaKind: number;
  count: number;
  occurredAt: string;
  dryRun: boolean;
  notificationStatus: string;
}

interface Statistics {
  strikes: { total: number; recovered: number };
  removals: { total: number };
  cleaned: { total: number; stopped: number };
  searches: {
    total: number;
    completed: number;
    failed: number;
    grabbed: number;
  };
  cycles: {
    total: number;
    searches: number;
    grabbed: number;
    upgrades: number;
  };
  jobs: { total: number; completed: number; failed: number };
  health: {
    ready: boolean;
    database: string;
    fileSystem: string;
    internetUnavailable: boolean;
  };
}

const notificationLabels: Record<string, string> = {
  pending: 'Waiting to send',
  sending: 'Sending',
  sent: 'Sent',
  skipped: 'Not requested',
  failed: 'One or more deliveries failed',
  ambiguous: 'Delivery uncertain after interruption',
};

function readableReason(reason: string) {
  return reason
    .replace(/([a-z])([A-Z])/g, '$1 $2')
    .replace(/[-_]/g, ' ')
    .replace(/^./, (first) => first.toUpperCase());
}

function HygieneActivity() {
  const [hours, setHours] = useState(168);
  const [includeDryRun, setIncludeDryRun] = useState(false);
  const [before, setBefore] = useState(0);
  const [includeJobs, setIncludeJobs] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const stats = useApiQuery<Statistics>({
    path: `/hygiene/activity/stats?hours=${hours}&includeDryRun=${includeDryRun}`,
  });
  const entries = useApiQuery<ActivityEntry[]>({
    path: `/hygiene/activity?before=${before}&limit=50&includeJobs=${includeJobs}`,
  });
  const types = useApiQuery<{ eventType: string; label: string }[]>({
    path: '/hygiene/activity/types',
  });
  const handleHours = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) =>
      setHours(Number(event.target.value)),
    []
  );
  const handleDryRun = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) =>
      setIncludeDryRun(event.target.checked),
    []
  );
  const handleLatest = useCallback(() => setBefore(0), []);
  const handleJobs = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) => {
      setIncludeJobs(event.target.checked);
      setBefore(0);
    },
    []
  );
  const handleOlder = useCallback(() => {
    const rows = entries.data;
    if (rows?.length) {
      setBefore(rows[rows.length - 1].id);
    }
  }, [entries.data]);
  const handleRefresh = useCallback(async () => {
    setRefreshing(true);
    try {
      await Promise.all([stats.refetch(), entries.refetch()]);
    } finally {
      setRefreshing(false);
    }
  }, [stats, entries]);
  const data = stats.data;

  return (
    <Stack gap="large" className={styles.sections}>
      <Surface elevation="low" padding="large">
        <Stack gap="medium">
          <Heading level={2}>Hygiene activity</Heading>
          <Text tone="secondary">
            See what automation has done and whether it needs attention.
            Statistics start with this build and retain up to one year of
            activity.
          </Text>
          <Cluster gap="medium">
            <label className={styles.formField}>
              <span>Timeframe</span>
              <select
                aria-label="Timeframe"
                className={styles.formControl}
                value={hours}
                onChange={handleHours}
              >
                <option value={24}>Last 24 hours</option>
                <option value={168}>Last 7 days</option>
                <option value={720}>Last 30 days</option>
                <option value={8760}>Last year</option>
              </select>
            </label>
            <label className={styles.toggleLabel}>
              <input
                className={styles.checkbox}
                type="checkbox"
                checked={includeDryRun}
                onChange={handleDryRun}
              />
              Include dry runs in statistics
            </label>
            <Button isDisabled={refreshing} onPress={handleRefresh}>
              {refreshing ? 'Refreshing…' : 'Refresh activity'}
            </Button>
          </Cluster>
          {stats.isLoading ? (
            <Text role="status">Loading statistics…</Text>
          ) : null}
          {stats.isError ? (
            <Alert kind="danger" role="alert">
              Unable to load statistics. Refresh to try again.
            </Alert>
          ) : null}
          {data ? (
            <>
              <ul className={styles.ruleSummaryList}>
                <li>
                  <Surface padding="medium" variant="subtle">
                    <Heading level={3}>{data.strikes.total} strikes</Heading>
                    <Text>{data.strikes.recovered} downloads recovered</Text>
                  </Surface>
                </li>
                <li>
                  <Surface padding="medium" variant="subtle">
                    <Heading level={3}>
                      {data.removals.total} queue removals
                    </Heading>
                    <Text>
                      {data.cleaned.total} completed downloads removed ·{' '}
                      {data.cleaned.stopped} stopped
                    </Text>
                  </Surface>
                </li>
                <li>
                  <Surface padding="medium" variant="subtle">
                    <Heading level={3}>{data.searches.total} searches</Heading>
                    <Text>
                      {data.searches.grabbed} found releases ·{' '}
                      {data.searches.failed} failed
                    </Text>
                  </Surface>
                </li>
                <li>
                  <Surface padding="medium" variant="subtle">
                    <Heading level={3}>
                      {data.cycles.total} completed search cycles
                    </Heading>
                    <Text>
                      {data.jobs.completed} routine runs completed ·{' '}
                      {data.jobs.failed} failed
                    </Text>
                  </Surface>
                </li>
              </ul>
              <Alert kind={data.health.ready ? 'success' : 'warning'}>
                {data.health.ready
                  ? 'Application readiness checks passed.'
                  : 'A readiness check needs attention. Open System → Status for details; newly started clients may still be awaiting their first check.'}
              </Alert>
            </>
          ) : null}
          <Text tone="secondary">
            Choose notifications under Settings → Connect. Each provider can
            subscribe to specific Hygiene events. Dry runs never send
            notifications.
          </Text>
        </Stack>
      </Surface>
      <Surface elevation="low" padding="large">
        <Stack gap="medium">
          <Heading level={2}>Recent events</Heading>
          <label className={styles.toggleLabel}>
            <input
              className={styles.checkbox}
              type="checkbox"
              checked={includeJobs}
              onChange={handleJobs}
            />
            Show routine runs
          </label>
          <Text tone="secondary">
            The event log includes dry runs. “Sent” means the notification
            service accepted the request. An uncertain delivery was interrupted
            and has not been repeated. Failed delivery can still mean other
            providers received the event.
          </Text>
          {entries.isError ? (
            <Alert kind="danger" role="alert">
              Unable to load activity.
            </Alert>
          ) : null}
          {entries.isLoading ? (
            <Text role="status">Loading events…</Text>
          ) : null}
          {entries.data?.length === 0 ? (
            <Text>No events in this page.</Text>
          ) : null}
          {entries.data?.map((entry) => (
            <Surface key={entry.id} padding="medium" variant="subtle">
              <Stack gap="xSmall">
                <Heading level={3}>
                  {types.data?.find(
                    (type) => type.eventType === entry.eventType
                  )?.label ?? entry.eventType}
                  {entry.dryRun ? ' (dry run)' : ''}
                </Heading>
                <Text>
                  <time dateTime={entry.occurredAt}>
                    {new Date(entry.occurredAt).toLocaleString()}
                  </time>
                  {entry.mediaKind
                    ? ` · ${
                        ['', 'Movies', 'TV', 'Music'][entry.mediaKind] ??
                        'Media'
                      }`
                    : ''}
                </Text>
                <Text size="small" tone="secondary">
                  {entry.reason ? `${readableReason(entry.reason)} · ` : ''}
                  Notifications:{' '}
                  {notificationLabels[entry.notificationStatus] ??
                    readableReason(entry.notificationStatus)}
                </Text>
              </Stack>
            </Surface>
          ))}
          <Cluster gap="small">
            <Button
              isDisabled={before === 0 || entries.isLoading}
              onPress={handleLatest}
            >
              Latest events
            </Button>
            <Button
              isDisabled={entries.data?.length !== 50 || entries.isLoading}
              onPress={handleOlder}
            >
              Older events
            </Button>
          </Cluster>
        </Stack>
      </Surface>
    </Stack>
  );
}

export default HygieneActivity;
