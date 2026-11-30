import React, {
  ChangeEvent,
  FormEvent,
  MouseEvent,
  useCallback,
  useEffect,
  useId,
  useMemo,
  useState,
} from 'react';
import { Tab, TabList, TabPanel, Tabs } from 'react-tabs';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import { Stack } from 'Components/Layout';
import Button from 'Components/Link/Button';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import Surface from 'Components/Surface';
import { Heading, Text } from 'Components/Typography';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import fetchJson, { ApiError, apiRoot } from 'Utilities/Fetch/fetchJson';
import styles from './ProactiveSearch.css';

interface SearchConfig {
  enabled: boolean;
  dryRun: boolean;
  roundRobin: boolean;
  timeZone: string;
}

interface Policy {
  scope: string;
  strategy: string;
  monitoredOnly: boolean;
  includeTags: string;
  skipTags: string;
  graceHours: number;
  followMovieAvailability: boolean;
  minimumCycleHours: number;
  quietHoursEnabled: boolean;
  quietStart: string;
  quietEnd: string;
  tvSearchMode: string;
  useQualityCutoff: boolean;
  useCustomFormatScore: boolean;
  ignoreStruckDownloads: boolean;
  restNoGrabItems: boolean;
  maxRestDays: number;
}

interface Schedule {
  enabled: boolean;
  intervalMinutes: number;
  activeDownloadLimit: number;
  recentGrabHours: number;
}

interface ScopeConfig {
  policy: Policy;
  schedule: Schedule;
}

interface Candidate {
  key: string;
  itemId: number;
  itemIds: number[];
  parentId: number;
  title: string;
  contentKind?: string;
  reason?: string;
  lastSearchTime?: string;
  customFormatGap?: number;
}

interface Preview {
  hasStarted: boolean;
  cycle: number;
  startedAt: string;
  nextCycleAt?: string;
  previousDurationSeconds?: number;
  pauseReason?: string;
  searched: number;
  remaining: number;
  resting: number;
  next: Candidate[];
  excluded: Candidate[];
}

interface SearchAttempt {
  id: number;
  scope: string;
  title?: string;
  contentKind?: string;
  outcome: string;
  reason?: string;
  dryRun: boolean;
  grabbed: number;
  startedAt: string;
}

interface SearchCommand {
  id: number;
  status: string;
  body?: { grabbedCount?: number };
}

const reasons: Record<string, string> = {
  'indexer-search-failed': 'Indexer search failed; not counted as a miss',
  'no-indexer-queried': 'No indexer could be queried',
  'eligibility-changed': 'Eligibility changed before the search',
  disabled: 'This schedule is off',
  'search-disabled': 'Automatic searching is off',
  'internet-unavailable': 'Waiting for Internet connectivity',
  'replacement-search-pending': 'Replacement searches go first',
  'active-download-limit': 'Waiting for a download slot',
  'quiet-hours': 'Paused for quiet hours',
  'search-in-progress': 'A search is running',
  'minimum-cycle-time': 'Waiting for the next cycle',
  'cycle-complete': 'Cycle complete; ready for the next scheduled run',
  'no-candidate': 'No eligible items',
  unmonitored: 'Not monitored',
  unavailable: 'Not released or available yet',
  'release-grace-period': 'Waiting after release',
  'excluded-tag': 'Excluded by a tag',
  'required-tag-missing': 'No matching include tag',
  'in-queue': 'Already in the queue',
  'grabbed-recently': 'Grabbed recently',
  'searched-recently': 'Searched recently',
  'searched-this-cycle': 'Searched in this cycle',
  'retry-limit': 'Recent download failures need attention',
  resting: 'Resting after searches found nothing',
  'no-grab': 'Search finished; nothing grabbed',
  grabbed: 'Release grabbed',
  'dry-run': 'Simulated; no search sent',
  failed: 'Search failed',
  interrupted: 'Interrupted; outcome unknown',
  searching: 'Search running',
  paused: 'Paused',
};

function describe(reason?: string) {
  return reason ? reasons[reason] ?? reason.replaceAll('-', ' ') : 'Ready';
}

function date(value?: string) {
  return value ? new Date(value).toLocaleString() : 'Never';
}

function errorMessage(error: unknown) {
  return error instanceof ApiError && error.statusCode === 400
    ? error.message
    : 'The request could not be completed. Please try again.';
}

async function write<T>(path: string, body: T, method: 'PUT' | 'POST' = 'PUT') {
  return fetchJson<T, T>({
    method,
    path: `${apiRoot}/hygiene/search/${path}`,
    headers: { 'X-Api-Key': window.Radarr.apiKey },
    body,
  });
}

function manualSearchBody(
  scope: string,
  item: Candidate
): Record<string, unknown> {
  if (scope.startsWith('movies-')) {
    return { name: commandNames.MOVIE_SEARCH, movieIds: [item.itemId] };
  }
  if (scope.startsWith('tv-')) {
    return {
      name: commandNames.EPISODE_SEARCH,
      episodeIds: item.itemIds.length ? item.itemIds : [item.itemId],
    };
  }
  return { name: commandNames.ALBUM_SEARCH, albumIds: [item.itemId] };
}

interface FieldProps {
  label: string;
  name: string;
  value: string | number | boolean;
  type?: string;
  min?: number;
  max?: number;
  help?: string;
  disabled?: boolean;
  onChange: (event: ChangeEvent<HTMLInputElement>) => void;
}

function Field({
  label,
  name,
  value,
  type,
  min,
  max,
  help,
  disabled,
  onChange,
}: FieldProps) {
  const id = useId();
  const checkbox = typeof value === 'boolean';
  return (
    <div className={checkbox ? styles.toggleField : styles.field}>
      <label htmlFor={id}>{label}</label>
      <input
        id={id}
        name={name}
        type={checkbox ? 'checkbox' : type ?? 'number'}
        checked={checkbox ? value : undefined}
        value={checkbox ? undefined : value}
        min={min}
        max={max}
        disabled={disabled}
        required={!checkbox}
        aria-describedby={help ? `${id}-help` : undefined}
        onChange={onChange}
      />
      {help ? <small id={`${id}-help`}>{help}</small> : null}
    </div>
  );
}

function SearchControls({
  config,
  onSaved,
}: {
  config: SearchConfig;
  onSaved: () => void;
}) {
  const [draft, setDraft] = useState(config);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();
  const handleChange = useCallback((event: ChangeEvent<HTMLInputElement>) => {
    const { name, checked } = event.target;
    setDraft((current) => ({ ...current, [name]: checked }));
    setNotice(undefined);
  }, []);
  const handleSave = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      setBusy(true);
      setError(undefined);
      try {
        await write('config', draft);
        onSaved();
        setNotice('Search controls saved.');
      } catch (failure) {
        setError(errorMessage(failure));
      } finally {
        setBusy(false);
      }
    },
    [draft, onSaved]
  );
  return (
    <Surface elevation="low" padding="large">
      <form onSubmit={handleSave}>
        <Stack gap="medium">
          <Heading level={3}>Automatic search</Heading>
          <Text>
            Replacement searches take priority. Each scheduled run searches one
            eligible movie, TV unit, or album.
          </Text>
          <Field
            label="Enable automatic searching"
            name="enabled"
            value={draft.enabled}
            help="Turning this off pauses both replacements and proactive searches. Manual searches remain available."
            onChange={handleChange}
          />
          <Field
            label="Dry run proactive searches"
            name="dryRun"
            value={draft.dryRun}
            help="Simulates selections in separate cycles. Replacement searches still run normally."
            onChange={handleChange}
          />
          <Field
            label="Rotate due media types fairly"
            name="roundRobin"
            value={draft.roundRobin}
            help="When several schedules are due, process the media type that ran least recently first."
            onChange={handleChange}
          />
          <Button type="submit" kind="primary" isDisabled={busy}>
            {busy ? 'Saving…' : 'Save search controls'}
          </Button>
          {notice ? <Alert role="status">{notice}</Alert> : null}
          {error ? (
            <Alert kind="danger" role="alert">
              {error}
            </Alert>
          ) : null}
        </Stack>
      </form>
    </Surface>
  );
}

function TagFilters({
  policy,
  onChange,
}: {
  policy: Policy;
  onChange: (name: string, value: string) => void;
}) {
  const tags = useApiQuery<{ id: number; label: string }[]>({ path: '/tag' });
  const handleTag = useCallback(
    (event: ChangeEvent<HTMLInputElement>) => {
      const { name, value, checked } = event.target;
      const current = new Set(
        (name === 'includeTags' ? policy.includeTags : policy.skipTags)
          ?.split(',')
          .filter(Boolean)
      );
      if (checked) {
        current.add(value);
      } else {
        current.delete(value);
      }
      onChange(name, [...current].join(','));
    },
    [policy, onChange]
  );
  return (
    <div className={styles.settingsGrid}>
      {(['includeTags', 'skipTags'] as const).map((name) => (
        <fieldset key={name} className={styles.tagChoices}>
          <legend>
            {name === 'includeTags'
              ? 'Include any of these tags'
              : 'Skip any of these tags'}
          </legend>
          <Text tone="secondary">
            {name === 'includeTags'
              ? 'None selected includes every item.'
              : 'Skip tags take precedence over include tags.'}
          </Text>
          {tags.data?.map((tag) => (
            <label key={tag.id}>
              <input
                type="checkbox"
                name={name}
                value={tag.id}
                checked={
                  policy[name]?.split(',').includes(String(tag.id)) ?? false
                }
                onChange={handleTag}
              />
              {tag.label}
            </label>
          ))}
          {tags.isError ? (
            <Alert kind="danger">Unable to load tags.</Alert>
          ) : null}
          {tags.data?.length === 0 ? (
            <Text>No library tags configured.</Text>
          ) : null}
        </fieldset>
      ))}
    </div>
  );
}

function ScopeSettings({
  scope,
  onSaved,
}: {
  scope: string;
  onSaved: () => void;
}) {
  const query = useApiQuery<ScopeConfig>({
    path: `/hygiene/search/${scope}/config`,
  });
  const [draft, setDraft] = useState<ScopeConfig>();
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();
  const strategyId = useId();
  const modeId = useId();
  useEffect(() => {
    if (query.data && !draft) {
      setDraft(query.data);
    }
  }, [query.data, draft]);
  const changePolicy = useCallback((name: string, value: string) => {
    setDraft((current) =>
      current
        ? { ...current, policy: { ...current.policy, [name]: value } }
        : current
    );
    setNotice(undefined);
  }, []);
  const handleSelect = useCallback(
    (event: ChangeEvent<HTMLSelectElement>) => {
      changePolicy(event.target.name, event.target.value);
    },
    [changePolicy]
  );
  const handleChange = useCallback((event: ChangeEvent<HTMLInputElement>) => {
    const { name, type, value, checked } = event.target;
    const [section, key] = name.split('.');
    const fieldValue = type === 'checkbox' ? checked : value;
    setDraft((current) =>
      current
        ? {
            ...current,
            [section]: {
              ...current[section as keyof ScopeConfig],
              [key]: type === 'number' ? Number(value) : fieldValue,
            },
          }
        : current
    );
    setNotice(undefined);
  }, []);
  const handleSave = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      if (!draft) {
        return;
      }
      setBusy(true);
      setError(undefined);
      try {
        const saved = await write(`${scope}/config`, draft);
        setDraft(saved);
        setNotice('Schedule and selection settings saved.');
        onSaved();
      } catch (failure) {
        setError(errorMessage(failure));
      } finally {
        setBusy(false);
      }
    },
    [draft, scope, onSaved]
  );
  if (!draft) {
    return (
      <Alert kind={query.isError ? 'danger' : 'info'}>
        {query.isError
          ? 'Unable to load search settings.'
          : 'Loading search settings…'}
      </Alert>
    );
  }
  const { policy, schedule } = draft;
  return (
    <Surface elevation="low" padding="large">
      <form onSubmit={handleSave}>
        <Stack gap="medium">
          <Heading level={3}>Schedule and selection</Heading>
          <Field
            label="Enable this schedule"
            name="schedule.enabled"
            value={schedule.enabled}
            onChange={handleChange}
          />
          <div className={styles.settingsGrid}>
            <Field
              label="Search interval (minutes)"
              name="schedule.intervalMinutes"
              value={schedule.intervalMinutes}
              min={5}
              max={1440}
              onChange={handleChange}
            />
            <Field
              label="Active download limit"
              name="schedule.activeDownloadLimit"
              value={schedule.activeDownloadLimit}
              min={0}
              max={100}
              help="Zero disables the limit. Only downloads still active in a client count."
              onChange={handleChange}
            />
            <Field
              label="Recent grab window (hours)"
              name="schedule.recentGrabHours"
              value={schedule.recentGrabHours}
              min={0}
              max={168}
              help="Zero disables this check."
              onChange={handleChange}
            />
            <Field
              label="Minimum cycle time (hours)"
              name="policy.minimumCycleHours"
              value={policy.minimumCycleHours}
              min={0}
              max={8760}
              help="Counted from the start of a cycle. Also protects items searched recently by other tools."
              onChange={handleChange}
            />
            <div className={styles.field}>
              <label htmlFor={strategyId}>Selection strategy</label>
              <select
                id={strategyId}
                name="strategy"
                value={policy.strategy}
                onChange={handleSelect}
              >
                <option value="oldest-search-first">Oldest search first</option>
                <option value="oldest-search-weighted">
                  Favor older searches
                </option>
                <option value="balanced-weighted">
                  Balance new and long-waiting items
                </option>
                <option value="newest-first">Newest additions first</option>
                <option value="newest-weighted">Favor new additions</option>
                <option value="random">Random</option>
                <option value="custom-format-gap-weighted">
                  Favor custom-format gaps
                </option>
              </select>
            </div>
          </div>
          <details>
            <summary>Filters, quiet hours, and advanced options</summary>
            <Stack gap="medium" className={styles.advancedSettings}>
              <Field
                label="Monitored items only"
                name="policy.monitoredOnly"
                value={policy.monitoredOnly}
                onChange={handleChange}
              />
              {scope.startsWith('movies-') ? (
                <Field
                  label="Follow movie availability settings"
                  name="policy.followMovieAvailability"
                  value={policy.followMovieAvailability}
                  help="Uses each movie’s minimum availability. Turn off to use release dates and the grace period."
                  onChange={handleChange}
                />
              ) : null}
              <Field
                label="Wait after release (hours)"
                name="policy.graceHours"
                value={policy.graceHours}
                min={0}
                max={8760}
                disabled={
                  scope.startsWith('movies-') && policy.followMovieAvailability
                }
                help="Zero allows searching immediately after release."
                onChange={handleChange}
              />
              <TagFilters policy={policy} onChange={changePolicy} />
              {scope.endsWith('-upgrades') ? (
                <>
                  <Field
                    label="Search below the quality cutoff"
                    name="policy.useQualityCutoff"
                    value={policy.useQualityCutoff}
                    onChange={handleChange}
                  />
                  <Field
                    label="Search below the custom-format cutoff"
                    name="policy.useCustomFormatScore"
                    value={policy.useCustomFormatScore}
                    help="Scores existing files against the current profile before selection."
                    onChange={handleChange}
                  />
                </>
              ) : null}
              {scope.startsWith('tv-') ? (
                <div className={styles.field}>
                  <label htmlFor={modeId}>TV search mode</label>
                  <select
                    id={modeId}
                    name="tvSearchMode"
                    value={policy.tvSearchMode}
                    onChange={handleSelect}
                  >
                    <option value="episodes">One episode per run</option>
                    <option value="auto">
                      Whole season when every aired episode needs a search
                    </option>
                    <option value="seasons">Whole seasons</option>
                  </select>
                  <small>
                    Specials and airing anime use individual episodes. Completed
                    anime seasons can use season searches.
                  </small>
                </div>
              ) : null}
              <Field
                label="Ignore currently struck downloads in the active limit"
                name="policy.ignoreStruckDownloads"
                value={policy.ignoreStruckDownloads}
                help="May allow more downloads while stalled or slow transfers recover."
                onChange={handleChange}
              />
              <Field
                label="Quiet hours"
                name="policy.quietHoursEnabled"
                value={policy.quietHoursEnabled}
                help="Pauses proactive searches only; replacements continue."
                onChange={handleChange}
              />
              {policy.quietHoursEnabled ? (
                <div className={styles.settingsGrid}>
                  <Field
                    label="Quiet hours start"
                    name="policy.quietStart"
                    value={policy.quietStart}
                    type="time"
                    onChange={handleChange}
                  />
                  <Field
                    label="Quiet hours end"
                    name="policy.quietEnd"
                    value={policy.quietEnd}
                    type="time"
                    onChange={handleChange}
                  />
                </div>
              ) : null}
              <Field
                label="Rest items that find nothing"
                name="policy.restNoGrabItems"
                value={policy.restNoGrabItems}
                help="After three searches with no grab, rest for 1, 2, 4, then at most 8 cycles. Failures do not count as misses."
                onChange={handleChange}
              />
              <Field
                label="Maximum rest (days)"
                name="policy.maxRestDays"
                value={policy.maxRestDays}
                min={1}
                max={365}
                onChange={handleChange}
              />
            </Stack>
          </details>
          <Button type="submit" kind="primary" isDisabled={busy}>
            {busy ? 'Saving…' : 'Save this schedule'}
          </Button>
          {notice ? <Alert role="status">{notice}</Alert> : null}
          {error ? (
            <Alert kind="danger" role="alert">
              {error}
            </Alert>
          ) : null}
        </Stack>
      </form>
    </Surface>
  );
}

function CyclePreview({ scope, dryRun }: { scope: string; dryRun: boolean }) {
  const query = useApiQuery<Preview>({
    path: `/hygiene/search/${scope}/preview?dryRun=${dryRun}`,
  });
  const [filter, setFilter] = useState('');
  const [reason, setReason] = useState('');
  const [offset, setOffset] = useState(0);
  const [pending, setPending] = useState<Candidate | 'reset'>();
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();
  const [commandId, setCommandId] = useState<number>();
  const filterId = useId();
  const reasonId = useId();
  const preview = query.data;
  const refresh = useCallback(() => {
    query.refetch();
  }, [query]);
  const handleFilter = useCallback((event: ChangeEvent<HTMLInputElement>) => {
    setFilter(event.target.value);
    setOffset(0);
  }, []);
  const handleReason = useCallback((event: ChangeEvent<HTMLSelectElement>) => {
    setReason(event.target.value);
    setOffset(0);
  }, []);
  const previous = useCallback(
    () => setOffset((value) => Math.max(0, value - 50)),
    []
  );
  const next = useCallback(() => setOffset((value) => value + 50), []);
  const cancel = useCallback(() => {
    if (!busy) {
      setPending(undefined);
    }
  }, [busy]);
  const reset = useCallback(() => setPending('reset'), []);
  const search = useCallback(
    (event: MouseEvent<HTMLButtonElement>) => {
      const item = [
        ...(preview?.next ?? []),
        ...(preview?.excluded ?? []),
      ].find((candidate) => candidate.key === event.currentTarget.dataset.key);
      setPending(item);
    },
    [preview]
  );
  const confirm = useCallback(async () => {
    if (!pending || busy) {
      return;
    }
    setBusy(true);
    setError(undefined);
    try {
      if (pending === 'reset') {
        await write(`${scope}/reset?dryRun=${dryRun}`, undefined, 'POST');
        setNotice(
          `${
            dryRun ? 'Dry-run' : 'Live'
          } cycle reset. Rest history is preserved.`
        );
      } else {
        const body = manualSearchBody(scope, pending);
        const command = await fetchJson<SearchCommand, typeof body>({
          method: 'POST',
          path: `${apiRoot}/command`,
          headers: { 'X-Api-Key': window.Radarr.apiKey },
          body,
        });
        setCommandId(command.id);
        setNotice(`Manual search queued for ${pending.title}.`);
      }
      setPending(undefined);
      refresh();
    } catch (failure) {
      setError(errorMessage(failure));
    } finally {
      setBusy(false);
    }
  }, [pending, busy, scope, dryRun, refresh]);
  useEffect(() => {
    if (!commandId) {
      return undefined;
    }
    let cancelled = false;
    let checking = false;
    const check = async () => {
      if (checking) {
        return;
      }
      checking = true;
      try {
        const command = await fetchJson<SearchCommand, undefined>({
          path: `${apiRoot}/command/${commandId}`,
          headers: { 'X-Api-Key': window.Radarr.apiKey },
        });
        if (
          !cancelled &&
          command.status !== 'queued' &&
          command.status !== 'started'
        ) {
          setCommandId(undefined);
          setNotice(
            command.status === 'completed'
              ? `Manual search finished. ${
                  command.body?.grabbedCount ?? 'No confirmed count of'
                } releases grabbed.`
              : 'Manual search failed. Review the system logs for the cause.'
          );
          refresh();
        }
      } catch {
        if (!cancelled) {
          setError(
            'Unable to read the manual search result. Check Activity before retrying.'
          );
        }
      } finally {
        checking = false;
      }
    };
    const timer = window.setInterval(check, 3000);
    check();
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [commandId, refresh]);
  const excluded = useMemo(
    () =>
      (preview?.excluded ?? []).filter(
        (item) =>
          (!reason || item.reason === reason) &&
          item.title.toLowerCase().includes(filter.toLowerCase())
      ),
    [preview, reason, filter]
  );
  return (
    <Stack gap="large">
      <Surface elevation="low" padding="large">
        <Stack gap="medium">
          <div className={styles.scopeHeader}>
            <Heading level={3}>
              {dryRun ? 'Dry-run cycle' : 'Live cycle'} {preview?.cycle}
            </Heading>
            <Button isDisabled={query.isFetching} onPress={refresh}>
              Refresh preview
            </Button>
            <Button
              isDisabled={
                !preview?.searched ||
                preview.pauseReason === 'search-in-progress' ||
                busy
              }
              onPress={reset}
            >
              Reset cycle
            </Button>
          </div>
          <Text tone="secondary">
            Preview does not search or save progress. Scheduled searches use the
            same filters and selection order.
          </Text>
          {query.isError ? (
            <Alert kind="danger">Unable to load search eligibility.</Alert>
          ) : null}
          {query.isLoading && !preview ? <Alert>Loading cycle…</Alert> : null}
          {preview ? (
            <>
              <Alert role="status">{describe(preview.pauseReason)}</Alert>
              <ul className={styles.counts}>
                <li>{preview.searched} searched this cycle</li>
                <li>{preview.remaining} left</li>
                <li>{preview.resting} resting</li>
                <li>
                  {preview.hasStarted
                    ? `Started ${date(preview.startedAt)}`
                    : 'Cycle starts with the first search'}
                </li>
                {preview.previousDurationSeconds == null ? null : (
                  <li>
                    Previous cycle:{' '}
                    {Math.round(preview.previousDurationSeconds / 60)} minutes
                  </li>
                )}
                {preview.nextCycleAt ? (
                  <li>
                    Next cycle no earlier than {date(preview.nextCycleAt)}
                  </li>
                ) : null}
              </ul>
              <Heading level={4}>Next up</Heading>
              <ol className={styles.list}>
                {preview.next.map((item) => (
                  <li key={item.key}>
                    {item.title}
                    <span>
                      {item.contentKind} · Last searched{' '}
                      {date(item.lastSearchTime)}
                    </span>
                  </li>
                ))}
              </ol>
              {preview.next.length === 0 ? (
                <Text>No items ready to search in this cycle.</Text>
              ) : null}
            </>
          ) : null}
          {notice ? <Alert role="status">{notice}</Alert> : null}
          {error ? (
            <Alert kind="danger" role="alert">
              {error}
            </Alert>
          ) : null}
        </Stack>
      </Surface>
      <ScopeSettings scope={scope} onSaved={refresh} />
      <Surface elevation="low" padding="large">
        <Stack gap="medium">
          <Heading level={3}>Excluded items</Heading>
          <div className={styles.filter}>
            <label htmlFor={filterId}>Title</label>
            <input
              id={filterId}
              type="search"
              value={filter}
              onChange={handleFilter}
            />
            <label htmlFor={reasonId}>Reason</label>
            <select id={reasonId} value={reason} onChange={handleReason}>
              <option value="">All reasons</option>
              {[...new Set(preview?.excluded.map((item) => item.reason))]
                .filter(Boolean)
                .map((value) => (
                  <option key={value} value={value}>
                    {describe(value)}
                  </option>
                ))}
            </select>
          </div>
          <ul className={styles.list}>
            {excluded.slice(offset, offset + 50).map((item) => (
              <li key={item.key}>
                <div className={styles.skippedItem}>
                  <div className={styles.itemDetails}>
                    {item.title}
                    <span>{describe(item.reason)}</span>
                  </div>
                  <Button
                    data-key={item.key}
                    isDisabled={busy || !!commandId}
                    onPress={search}
                  >
                    Search manually
                  </Button>
                </div>
              </li>
            ))}
          </ul>
          {excluded.length === 0 ? (
            <Text>No excluded items match these filters.</Text>
          ) : null}
          <div className={styles.pager}>
            <Button isDisabled={offset === 0} onPress={previous}>
              Previous
            </Button>
            <Text>
              {excluded.length ? offset + 1 : 0}–
              {Math.min(offset + 50, excluded.length)} of {excluded.length}
            </Text>
            <Button isDisabled={offset + 50 >= excluded.length} onPress={next}>
              Next
            </Button>
          </div>
        </Stack>
      </Surface>
      <ConfirmModal
        isOpen={!!pending}
        title={
          pending === 'reset'
            ? 'Reset this search cycle?'
            : 'Run a manual search?'
        }
        message={
          pending === 'reset'
            ? 'Starts a new cycle immediately and skips the minimum cycle wait once. Existing rest periods remain.'
            : `Search ${
                pending?.title ?? ''
              } now, including unmonitored items? This sends real indexer requests even when automatic searching is off or dry run is on.`
        }
        confirmLabel={pending === 'reset' ? 'Reset cycle' : 'Search now'}
        isSpinning={busy}
        onConfirm={confirm}
        onCancel={cancel}
      />
    </Stack>
  );
}

function SearchHistory() {
  const [before, setBefore] = useState(0);
  const [scope, setScope] = useState('');
  const [kind, setKind] = useState('');
  const scopeId = useId();
  const kindId = useId();
  const query = useApiQuery<SearchAttempt[]>({
    path: `/hygiene/search/history?before=${before}&scope=${scope}&contentKind=${kind}`,
  });
  const latest = useCallback(() => {
    setBefore(0);
    query.refetch();
  }, [query]);
  const older = useCallback(
    () => setBefore(query.data?.at(-1)?.id ?? 0),
    [query.data]
  );
  const handleScope = useCallback((event: ChangeEvent<HTMLSelectElement>) => {
    setScope(event.target.value);
    setBefore(0);
  }, []);
  const handleKind = useCallback((event: ChangeEvent<HTMLSelectElement>) => {
    setKind(event.target.value);
    setBefore(0);
  }, []);
  return (
    <Surface elevation="low" padding="large">
      <Stack gap="medium">
        <Heading level={3}>Search history</Heading>
        <div className={styles.filter}>
          <label htmlFor={scopeId}>Schedule</label>
          <select id={scopeId} value={scope} onChange={handleScope}>
            <option value="">All schedules</option>
            {['movies', 'tv', 'music'].flatMap((media) =>
              ['missing', 'upgrades'].map((mode) => (
                <option key={`${media}-${mode}`} value={`${media}-${mode}`}>
                  {
                    (
                      { tv: 'TV', movies: 'Movies', music: 'Music' } as Record<
                        string,
                        string
                      >
                    )[media]
                  }{' '}
                  · {mode}
                </option>
              ))
            )}
          </select>
          <label htmlFor={kindId}>TV content</label>
          <select id={kindId} value={kind} onChange={handleKind}>
            <option value="">All kinds</option>
            {['Standard', 'Daily', 'Anime', 'Special'].map((value) => (
              <option key={value}>{value}</option>
            ))}
          </select>
        </div>
        {query.isError ? (
          <Alert kind="danger">Unable to load search history.</Alert>
        ) : null}
        <ul className={styles.list}>
          {query.data?.map((run) => (
            <li key={run.id}>
              <div className={styles.itemDetails}>
                <strong>{run.title || run.scope.replaceAll('-', ' ')}</strong>
                <span>
                  {date(run.startedAt)} · {describe(run.outcome)}
                  {run.dryRun ? ' · Dry run' : ''}
                  {run.contentKind ? ` · ${run.contentKind}` : ''}
                </span>
                {run.reason ? <span>{describe(run.reason)}</span> : null}
                {run.grabbed > 0 ? (
                  <span>{run.grabbed} releases grabbed</span>
                ) : null}
              </div>
            </li>
          ))}
        </ul>
        {query.data?.length === 0 ? (
          <Text>No search runs recorded here yet.</Text>
        ) : null}
        <div className={styles.pager}>
          <Button onPress={latest}>Latest</Button>
          <Button
            isDisabled={!query.data || query.data.length < 50}
            onPress={older}
          >
            Older runs
          </Button>
        </div>
      </Stack>
    </Surface>
  );
}

function ProactiveSearch() {
  const query = useApiQuery<SearchConfig>({ path: '/hygiene/search/config' });
  const [selectedKind, setSelectedKind] = useState(0);
  const [mode, setMode] = useState('missing');
  const [viewDryRun, setViewDryRun] = useState(false);
  const modeId = useId();
  const handleMode = useCallback(
    (event: ChangeEvent<HTMLSelectElement>) => setMode(event.target.value),
    []
  );
  const handleView = useCallback(
    (event: ChangeEvent<HTMLInputElement>) =>
      setViewDryRun(event.target.checked),
    []
  );
  const refresh = useCallback(() => {
    query.refetch();
  }, [query]);
  return (
    <Stack gap="large" className={styles.content}>
      <header>
        <Heading level={2}>Proactive search</Heading>
        <Text tone="secondary">
          Work through your library at a steady pace, with visible progress and
          reasons for every skipped item.
        </Text>
      </header>
      {query.isError ? (
        <Alert kind="danger">Unable to load search controls.</Alert>
      ) : null}
      {query.data ? (
        <SearchControls
          key={`${query.data.enabled}-${query.data.dryRun}-${query.data.roundRobin}`}
          config={query.data}
          onSaved={refresh}
        />
      ) : null}
      {query.data?.dryRun ? (
        <Alert>
          Scheduled proactive searches are simulating. Select “View dry-run
          cycles” to see their progress.
        </Alert>
      ) : null}
      <div className={styles.filter}>
        <label htmlFor={modeId}>Search for</label>
        <select id={modeId} value={mode} onChange={handleMode}>
          <option value="missing">Missing items</option>
          <option value="upgrades">Quality and format upgrades</option>
        </select>
        <label className={styles.viewToggle}>
          <input type="checkbox" checked={viewDryRun} onChange={handleView} />{' '}
          View dry-run cycles
        </label>
      </div>
      <Text tone="secondary">
        Quiet hours use the server timezone:{' '}
        {query.data?.timeZone ?? 'loading…'}. Replacement searches keep their
        priority across Movies, TV, and Music.
      </Text>
      <Tabs selectedIndex={selectedKind} onSelect={setSelectedKind}>
        <TabList className={styles.tabList} aria-label="Proactive search media">
          {['Movies', 'TV shows', 'Music'].map((label) => (
            <Tab
              key={label}
              className={styles.tab}
              selectedClassName={styles.selectedTab}
            >
              {label}
            </Tab>
          ))}
        </TabList>
        {['movies', 'tv', 'music'].map((media) => (
          <TabPanel
            key={media}
            className={styles.tabPanel}
            selectedClassName={styles.selectedPanel}
          >
            <CyclePreview
              key={`${media}-${mode}-${viewDryRun}`}
              scope={`${media}-${mode}`}
              dryRun={viewDryRun}
            />
          </TabPanel>
        ))}
      </Tabs>
      <SearchHistory />
    </Stack>
  );
}

export default ProactiveSearch;
