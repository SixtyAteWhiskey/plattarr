import React, { FormEvent, useCallback, useEffect, useState } from 'react';
import Alert from 'Components/Alert';
import { Stack } from 'Components/Layout';
import Button from 'Components/Link/Button';
import Surface from 'Components/Surface';
import { Heading, Text } from 'Components/Typography';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import fetchJson, { apiRoot } from 'Utilities/Fetch/fetchJson';
import styles from './Hygiene.css';

interface Schedule {
  scope: string;
  mode: string;
  intervalSeconds: number;
  cron: string;
  nextRunUtc?: string;
}
interface ScheduleSettings {
  schedules: Schedule[];
  timeZone?: string;
}
const names: Record<string, string> = {
  queue: 'Queue recovery',
  content: 'Content inspection',
  cleanup: 'Download cleanup',
  exclusions: 'qBittorrent exclusion sync',
};
const nativeDescriptions: Record<string, string> = {
  queue: 'Checks follow normal queue refreshes.',
  content: 'Checks follow normal queue refreshes.',
  cleanup: 'Uses the interval in Download cleanup.',
  exclusions: 'Uses the hourly exclusion-sync schedule.',
};

function description(schedule: Schedule) {
  if (schedule.mode === 'native') {
    return nativeDescriptions[schedule.scope];
  }
  if (schedule.mode === 'cron') {
    return 'Example: 0 0/5 * ? * * * runs every five minutes. Fields: seconds, minutes, hours, day, month, weekday, optional year.';
  }
  return 'Five minutes is 300 seconds; one hour is 3600 seconds.';
}

function HygieneSchedules() {
  const query = useApiQuery<ScheduleSettings>({ path: '/hygiene/schedules' });
  const [draft, setDraft] = useState<ScheduleSettings>();
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string>();
  const [saved, setSaved] = useState(false);
  useEffect(() => {
    if (query.data) {
      setDraft(query.data);
    }
  }, [query.data]);
  const handleChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => {
      const { name, value, dataset } = event.target;
      setDraft((current) =>
        current
          ? {
              ...current,
              schedules: current.schedules.map((schedule) =>
                schedule.scope === dataset.scope
                  ? {
                      ...schedule,
                      [name]:
                        name === 'intervalSeconds' ? Number(value) : value,
                    }
                  : schedule
              ),
            }
          : current
      );
      setSaved(false);
    },
    []
  );
  const handleDefaults = useCallback(() => {
    setDraft({
      schedules: Object.keys(names).map((scope) => ({
        scope,
        mode: 'native',
        intervalSeconds: 300,
        cron: '0 0/5 * ? * * *',
      })),
    });
    setSaved(false);
  }, []);
  const handleSave = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      if (!draft) {
        return;
      }
      setSaving(true);
      setError(undefined);
      try {
        await fetchJson<ScheduleSettings, ScheduleSettings>({
          method: 'PUT',
          path: `${apiRoot}/hygiene/schedules`,
          headers: { 'X-Api-Key': window.Radarr.apiKey },
          body: draft,
        });
        await query.refetch();
        setSaved(true);
      } catch {
        setError(
          'Unable to save schedules. Use intervals from 5 seconds to 7 days and valid Quartz cron expressions with a future execution time.'
        );
      } finally {
        setSaving(false);
      }
    },
    [draft, query]
  );

  return (
    <Surface elevation="low" padding="large">
      <Stack gap="medium">
        <Heading level={2}>Automatic schedules</Heading>
        <Text tone="secondary">
          Keep existing timing, choose a repeat interval, or use a Quartz cron
          expression. Each feature still needs its own enable switch and action
          permissions. Strike intervals continue to limit how quickly strikes
          accumulate.
        </Text>
        {query.isError ? (
          <Alert kind="danger">
            Unable to read schedules. Load defaults and save to repair invalid
            settings.
          </Alert>
        ) : null}
        {query.isError ? (
          <Button onPress={handleDefaults}>Load default schedules</Button>
        ) : null}
        {error ? (
          <Alert kind="danger" role="alert">
            {error}
          </Alert>
        ) : null}
        {saved ? (
          <Alert kind="success" role="status">
            Schedules saved. Changed schedules begin at their next matching
            time.
          </Alert>
        ) : null}
        {draft ? (
          <details>
            <summary>Configure job schedules</summary>
            <form onSubmit={handleSave}>
              <Stack gap="medium">
                <Text>
                  Calendar schedules use the server time zone:{' '}
                  {draft.timeZone ?? 'server local time'}. Missed times combine
                  into one run; running jobs are never duplicated.
                </Text>
                {draft.schedules.map((schedule) => (
                  <Surface
                    key={schedule.scope}
                    component="section"
                    padding="medium"
                    variant="subtle"
                  >
                    <Heading level={3}>{names[schedule.scope]}</Heading>
                    <div className={styles.ruleForm}>
                      <div className={styles.formField}>
                        <label htmlFor={`hygiene-${schedule.scope}-timing`}>
                          {names[schedule.scope]} timing
                        </label>
                        <select
                          id={`hygiene-${schedule.scope}-timing`}
                          className={styles.formControl}
                          name="mode"
                          data-scope={schedule.scope}
                          value={schedule.mode}
                          onChange={handleChange}
                        >
                          <option value="native">Keep existing timing</option>
                          <option value="interval">Repeat interval</option>
                          <option value="cron">
                            Calendar schedule (Quartz cron)
                          </option>
                        </select>
                      </div>
                      {schedule.mode === 'interval' ? (
                        <label className={styles.formField}>
                          <span>
                            {names[schedule.scope]} interval (seconds)
                          </span>
                          <input
                            className={styles.formControl}
                            type="number"
                            min={5}
                            max={604800}
                            name="intervalSeconds"
                            data-scope={schedule.scope}
                            value={schedule.intervalSeconds}
                            onChange={handleChange}
                          />
                        </label>
                      ) : null}
                      {schedule.mode === 'cron' ? (
                        <label className={styles.formField}>
                          <span>{names[schedule.scope]} cron expression</span>
                          <input
                            className={styles.formControl}
                            name="cron"
                            data-scope={schedule.scope}
                            value={schedule.cron}
                            onChange={handleChange}
                          />
                        </label>
                      ) : null}
                    </div>
                    <Text tone="secondary">{description(schedule)}</Text>
                    {schedule.mode !== 'native' && schedule.nextRunUtc ? (
                      <Text>
                        Next saved schedule time:{' '}
                        {new Date(schedule.nextRunUtc).toLocaleString()}. Work
                        waits if the feature is disabled.
                      </Text>
                    ) : null}
                  </Surface>
                ))}
                <Button type="submit" isDisabled={saving}>
                  {saving ? 'Saving…' : 'Save schedules'}
                </Button>
              </Stack>
            </form>
          </details>
        ) : null}
      </Stack>
    </Surface>
  );
}

export default HygieneSchedules;
