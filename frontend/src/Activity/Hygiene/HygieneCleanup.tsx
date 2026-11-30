import React, {
  FormEvent,
  useCallback,
  useEffect,
  useId,
  useState,
} from 'react';
import Alert from 'Components/Alert';
import Button from 'Components/Link/Button';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import Surface from 'Components/Surface';
import { Heading, Text } from 'Components/Typography';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import fetchJson, { ApiError, apiRoot } from 'Utilities/Fetch/fetchJson';
import styles from './HygieneCleanup.css';

interface SeedingRule {
  id: number;
  name: string;
  enabled: boolean;
  priority: number;
  downloadClientId: number;
  categories: string;
  trackerPatterns: string;
  tagsAny: string;
  tagsAll: string;
  privacy: string;
  maxRatio: number;
  minSeedHours: number;
  maxSeedHours: number;
  minSeeders: number;
  inactiveDays: number;
  action: string;
  deleteSourceFiles: boolean;
}
interface CleanupClient {
  downloadClientId: number;
  enabled: boolean;
  ignoredDownloads: string;
  unlinkedEnabled: boolean;
  unlinkedCategories: string;
  unlinkedTarget: string;
  unlinkedUseTag: boolean;
  ignoredLinkRoots: string;
  deadEnabled: boolean;
  deadCategories: string;
  deadTarget: string;
  deadUseTag: boolean;
  deadStrikeLimit: number;
  orphanEnabled: boolean;
  scanRoots: string;
  quarantineRoot: string;
  excludePatterns: string;
  minimumAgeHours: number;
  purgeAfterHours: number | null;
}
interface ClientOption {
  id: number;
  name: string;
  supportsInventory: boolean;
  supportsSeeding: boolean;
}
interface CleanupOverview {
  settings: {
    enabled: boolean;
    intervalMinutes: number;
  };
  actionsEnabled: boolean;
  clients: CleanupClient[];
  rules: SeedingRule[];
  downloadClients: ClientOption[];
}
interface Candidate {
  key: string;
  title: string;
  downloadClient: string;
  ruleName?: string;
  operation: string;
  reason: string;
  eligible: boolean;
  wouldAct: boolean;
  deleteSourceFiles: boolean;
  sourcePath: string;
  target?: string;
  strikes?: number;
  strikeLimit?: number;
}
interface Preview {
  generatedAt: string;
  actionsEnabled: boolean;
  connectivityUnavailable: boolean;
  clients: {
    downloadClientId: number;
    name: string;
    available: boolean;
    error?: string;
  }[];
  candidates: Candidate[];
}
interface JournalAction {
  id: number;
  title: string;
  operation: string;
  status: string;
  reason: string;
  recoveryPath?: string;
  sourcePath: string;
  quarantinePath?: string;
  clientRemovalStatus: string;
  sourceDeletionStatus: string;
  createdAt: string;
}
const newRule: SeedingRule = {
  id: 0,
  name: '',
  enabled: false,
  priority: 10,
  downloadClientId: 0,
  categories: '',
  trackerPatterns: '',
  tagsAny: '',
  tagsAll: '',
  privacy: 'public',
  maxRatio: 2,
  minSeedHours: 24,
  maxSeedHours: -1,
  minSeeders: 0,
  inactiveDays: -1,
  action: 'stop',
  deleteSourceFiles: false,
};
const newClient: CleanupClient = {
  downloadClientId: 0,
  enabled: false,
  ignoredDownloads: '',
  unlinkedEnabled: false,
  unlinkedCategories: '',
  unlinkedTarget: 'unlinked',
  unlinkedUseTag: false,
  ignoredLinkRoots: '',
  deadEnabled: false,
  deadCategories: '',
  deadTarget: 'dead',
  deadUseTag: false,
  deadStrikeLimit: 3,
  orphanEnabled: false,
  scanRoots: '',
  quarantineRoot: '',
  excludePatterns: '',
  minimumAgeHours: 24,
  purgeAfterHours: null,
};
const operationNames: Record<string, string> = {
  stop: 'Stop seeding',
  delete: 'Remove torrent',
  'mark-unlinked': 'Mark unlinked',
  'mark-dead': 'Mark dead',
  quarantine: 'Move to quarantine',
};
interface CleanupConfirmation {
  path: string;
  body?: unknown;
  title: string;
  detail: string;
}
function SeedingRuleRow({
  item,
  busy,
  onEdit,
  onDelete,
}: {
  item: SeedingRule;
  busy: boolean;
  onEdit: (rule: SeedingRule) => void;
  onDelete: (id: number) => void;
}) {
  const handleEdit = useCallback(() => onEdit(item), [item, onEdit]);
  const handleDelete = useCallback(
    () => onDelete(item.id),
    [item.id, onDelete]
  );
  return (
    <li>
      <strong>
        {item.priority}. {item.name}
      </strong>{' '}
      · {item.enabled ? 'Enabled' : 'Disabled'} · {operationNames[item.action]}
      {item.deleteSourceFiles ? ' and source files' : ''}
      <div className={styles.actions}>
        <Button isDisabled={busy} onPress={handleEdit}>
          Edit {item.name}
        </Button>
        <Button isDisabled={busy} onPress={handleDelete}>
          Delete rule
        </Button>
      </div>
    </li>
  );
}
function CleanupCandidateRow({
  item,
  busy,
  onConfirm,
}: {
  item: Candidate;
  busy: boolean;
  onConfirm: (confirmation: CleanupConfirmation) => void;
}) {
  const handleRun = useCallback(() => {
    let detail = ' The current state will be checked again before acting.';
    if (item.deleteSourceFiles) {
      detail = ' Source files will be permanently deleted.';
    } else if (item.operation === 'quarantine') {
      detail = ' Content will remain available to restore from quarantine.';
    }
    onConfirm({
      path: 'action',
      body: {
        key: item.key,
      },
      title: operationNames[item.operation] ?? item.operation,
      detail: `${item.title}: ${item.reason}${detail}`,
    });
  }, [item, onConfirm]);
  let status = 'Held';
  if (item.wouldAct) {
    status = 'Ready to act';
  } else if (item.eligible) {
    status = 'Eligible; automation is off';
  }
  return (
    <Surface component="li" variant="subtle">
      <strong>{item.title}</strong>
      <p>
        {item.downloadClient} ·{' '}
        {operationNames[item.operation] ?? item.operation}
        {item.ruleName ? ` · ${item.ruleName}` : ''}
      </p>
      <p>
        <strong>{status}:</strong> {item.reason}
      </p>
      <p className={styles.path}>{item.sourcePath}</p>
      {item.target ? <p>Target: {item.target}</p> : null}
      {item.strikeLimit ? (
        <p>
          Dead observations: {item.strikes} of {item.strikeLimit}
        </p>
      ) : null}
      <Button isDisabled={busy || !item.wouldAct} onPress={handleRun}>
        Run this action
      </Button>
    </Surface>
  );
}
function CleanupJournalRow({
  item,
  busy,
  purgeEnabled,
  onRestore,
  onConfirm,
}: {
  item: JournalAction;
  busy: boolean;
  purgeEnabled: boolean;
  onRestore: (id: number) => void;
  onConfirm: (confirmation: CleanupConfirmation) => void;
}) {
  const handleRestore = useCallback(
    () => onRestore(item.id),
    [item.id, onRestore]
  );
  const handlePurge = useCallback(
    () =>
      onConfirm({
        path: `journal/${item.id}/purge`,
        body: {
          confirmation: 'DELETE QUARANTINED FILES',
        },
        title: 'Permanently delete quarantined files?',
        detail: `${item.title} will be permanently deleted after one more safety check. This cannot be undone.`,
      }),
    [item.id, item.title, onConfirm]
  );
  return (
    <Surface component="li" variant="subtle">
      <strong>{item.title}</strong>
      <p>
        {operationNames[item.operation] ?? item.operation} · {item.status} ·{' '}
        {new Date(item.createdAt).toLocaleString()}
      </p>
      <p>{item.reason}</p>
      {item.recoveryPath ? <p>{item.recoveryPath}</p> : null}
      <p className={styles.path}>Original: {item.sourcePath}</p>
      {item.quarantinePath ? (
        <p className={styles.path}>Quarantine: {item.quarantinePath}</p>
      ) : null}
      {item.operation === 'delete' ? (
        <p>
          Client removal: {item.clientRemovalStatus}. Source deletion:{' '}
          {item.sourceDeletionStatus}.
        </p>
      ) : null}
      {item.status === 'quarantined' ? (
        <div className={styles.actions}>
          <Button isDisabled={busy} onPress={handleRestore}>
            Restore files
          </Button>
          <Button
            kind="danger"
            isDisabled={busy || !purgeEnabled}
            onPress={handlePurge}
          >
            Permanently delete
          </Button>
        </div>
      ) : null}
    </Surface>
  );
}
function Field({
  label,
  value,
  onChange,
  type = 'text',
  hint,
  min,
  max,
  options,
}: {
  label: string;
  value: string | number | null;
  onChange: (value: string) => void;
  type?: 'text' | 'number' | 'textarea';
  hint?: string;
  min?: number;
  max?: number;
  options?: {
    value: string;
    label: string;
  }[];
}) {
  const id = useId();
  const handleTextareaChange = useCallback(
    (event: React.ChangeEvent<HTMLTextAreaElement>) =>
      onChange(event.target.value),
    [onChange]
  );
  const handleInputChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) =>
      onChange(event.target.value),
    [onChange]
  );
  const handleSelectChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) =>
      onChange(event.target.value),
    [onChange]
  );
  const textControl =
    type === 'textarea' ? (
      <textarea
        id={id}
        rows={3}
        value={value ?? ''}
        aria-describedby={hint ? `${id}-hint` : undefined}
        onChange={handleTextareaChange}
      />
    ) : (
      <input
        id={id}
        type={type}
        value={value ?? ''}
        min={min}
        max={max}
        step={type === 'number' ? 'any' : undefined}
        aria-describedby={hint ? `${id}-hint` : undefined}
        onChange={handleInputChange}
      />
    );
  return (
    <div className={styles.field}>
      <label htmlFor={id}>{label}</label>
      {options ? (
        <select
          id={id}
          value={value ?? ''}
          aria-describedby={hint ? `${id}-hint` : undefined}
          onChange={handleSelectChange}
        >
          {options.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      ) : (
        textControl
      )}
      {hint ? (
        <span id={`${id}-hint`} className={styles.hint}>
          {hint}
        </span>
      ) : null}
    </div>
  );
}
function Toggle({
  label,
  checked,
  onChange,
}: {
  label: string;
  checked: boolean;
  onChange: (value: boolean) => void;
}) {
  const handleToggleChange = useCallback(
    (event: React.ChangeEvent<HTMLInputElement>) =>
      onChange(event.target.checked),
    [onChange]
  );
  return (
    <label className={styles.toggle}>
      <input type="checkbox" checked={checked} onChange={handleToggleChange} />
      <span>{label}</span>
    </label>
  );
}
function HygieneCleanup() {
  const [journalCursors, setJournalCursors] = useState<number[]>([0]);
  const [pendingOnly, setPendingOnly] = useState(false);
  const journalBefore = journalCursors[journalCursors.length - 1];
  const overview = useApiQuery<CleanupOverview>({
    path: '/hygiene/cleanup',
  });
  const journal = useApiQuery<JournalAction[]>({
    path: `/hygiene/cleanup/journal?before=${journalBefore}&limit=50&pendingOnly=${pendingOnly}`,
  });
  const handleJournalModeChange = useCallback(
    (event: React.ChangeEvent<HTMLSelectElement>) => {
      setPendingOnly(event.target.value === 'pending');
      setJournalCursors([0]);
    },
    []
  );
  const handleOlderJournal = useCallback(() => {
    const last = journal.data?.at(-1);
    if (last) {
      setJournalCursors((cursors) => [...cursors, last.id]);
    }
  }, [journal.data]);
  const handleNewerJournal = useCallback(
    () => setJournalCursors((cursors) => cursors.slice(0, -1)),
    []
  );
  const handleLatestJournal = useCallback(() => {
    setJournalCursors([0]);
    journal.refetch();
  }, [journal]);
  const [schedule, setSchedule] = useState<CleanupOverview['settings']>({
    enabled: false,
    intervalMinutes: 60,
  });
  const [rule, setRule] = useState<SeedingRule>(newRule);
  const [client, setClient] = useState<CleanupClient>(newClient);
  const [preview, setPreview] = useState<Preview>();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [confirmation, setConfirmation] = useState<{
    path: string;
    body?: unknown;
    title: string;
    detail: string;
  }>();
  useEffect(() => {
    if (overview.data) {
      setSchedule(overview.data.settings);
    }
  }, [overview.data]);
  const request = useCallback(
    async (
      path: string,
      body?: unknown,
      method: 'POST' | 'PUT' | 'DELETE' = 'POST'
    ) => {
      setBusy(true);
      setError('');
      setMessage('');
      try {
        await fetchJson<unknown, unknown>({
          method,
          path: `${apiRoot}/hygiene/cleanup/${path}`,
          headers: {
            'X-Api-Key': window.Radarr.apiKey,
          },
          body,
        });
        await Promise.all([overview.refetch(), journal.refetch()]);
        setPreview(undefined);
        setMessage(
          path === 'run'
            ? 'Cleanup check queued. Refresh the preview and journal after it finishes.'
            : 'Saved. Refresh the preview to see the current result.'
        );
        setConfirmation(undefined);
        return true;
      } catch (caught) {
        setError(
          caught instanceof ApiError &&
            caught.statusCode === 400 &&
            caught.statusBody?.message
            ? caught.statusBody.message
            : 'Unable to complete this request. Refresh the preview and check client connections.'
        );
        return false;
      } finally {
        setBusy(false);
      }
    },
    [
      journal,
      overview,
      setBusy,
      setConfirmation,
      setError,
      setMessage,
      setPreview,
    ]
  );
  const refresh = useCallback(async () => {
    setBusy(true);
    setError('');
    try {
      const result = await fetchJson<Preview, undefined>({
        path: `${apiRoot}/hygiene/cleanup/preview`,
        headers: {
          'X-Api-Key': window.Radarr.apiKey,
        },
      });
      setPreview(result);
      await journal.refetch();
    } catch {
      setError(
        'Unable to build the cleanup preview. Check download client connections and try again.'
      );
    } finally {
      setBusy(false);
    }
  }, [journal, setBusy, setError, setPreview]);
  const saveRule = useCallback(
    async (event: FormEvent) => {
      event.preventDefault();
      if (
        await request(
          rule.id ? `rule/${rule.id}` : 'rule',
          rule,
          rule.id ? 'PUT' : 'POST'
        )
      ) {
        setRule(newRule);
      }
    },
    [request, rule, setRule]
  );
  const changeRule = useCallback(
    (key: keyof SeedingRule, value: string | number | boolean) =>
      setRule((current) => ({
        ...current,
        [key]: value,
      })),
    [setRule]
  );
  const changeClient = useCallback(
    (key: keyof CleanupClient, value: string | number | boolean | null) =>
      setClient((current) => ({
        ...current,
        [key]: value,
      })),
    [setClient]
  );
  const selectClient = useCallback(
    (id: string) =>
      setClient(
        overview.data?.clients.find(
          (item) => item.downloadClientId === Number(id)
        ) ?? {
          ...newClient,
          downloadClientId: Number(id),
        }
      ),
    [overview, setClient]
  );
  const options = overview.data?.downloadClients ?? [];
  const handleSaveSchedule = useCallback(
    (event: FormEvent) => {
      event.preventDefault();
      request('settings', schedule, 'PUT');
    },
    [request, schedule]
  );
  const handleEnableScheduledCleanupChecksChange = useCallback(
    (enabled: boolean) =>
      setSchedule({
        ...schedule,
        enabled,
      }),
    [schedule, setSchedule]
  );
  const handleCheckIntervalMinutesChange = useCallback(
    (value: string) =>
      setSchedule({
        ...schedule,
        intervalMinutes: Number(value),
      }),
    [schedule, setSchedule]
  );
  const handleRunCheck = useCallback(() => request('run'), [request]);
  const handleConfirm = useCallback(() => {
    if (confirmation && !busy) {
      request(confirmation.path, confirmation.body);
    }
  }, [busy, confirmation, request]);
  const handleCancel = useCallback(
    () => setConfirmation(undefined),
    [setConfirmation]
  );
  const handleRuleNameChange = useCallback(
    (value: string) => changeRule('name', value),
    [changeRule]
  );
  const handlePriorityChange = useCallback(
    (value: string) => changeRule('priority', Number(value)),
    [changeRule]
  );
  const handleTorrentClientChange = useCallback(
    (value: string) => changeRule('downloadClientId', Number(value)),
    [changeRule]
  );
  const handleCategoriesChange = useCallback(
    (value: string) => changeRule('categories', value),
    [changeRule]
  );
  const handleTrackerDomainsChange = useCallback(
    (value: string) => changeRule('trackerPatterns', value),
    [changeRule]
  );
  const handleAnyOfTheseTagsChange = useCallback(
    (value: string) => changeRule('tagsAny', value),
    [changeRule]
  );
  const handleAllOfTheseTagsChange = useCallback(
    (value: string) => changeRule('tagsAll', value),
    [changeRule]
  );
  const handleTorrentPrivacyChange = useCallback(
    (value: string) => changeRule('privacy', value),
    [changeRule]
  );
  const handleTargetRatioChange = useCallback(
    (value: string) => changeRule('maxRatio', Number(value)),
    [changeRule]
  );
  const handleMinimumSeedingHoursForRatioChange = useCallback(
    (value: string) => changeRule('minSeedHours', Number(value)),
    [changeRule]
  );
  const handleMaximumSeedingHoursChange = useCallback(
    (value: string) => changeRule('maxSeedHours', Number(value)),
    [changeRule]
  );
  const handleMinimumSeedersChange = useCallback(
    (value: string) => changeRule('minSeeders', Number(value)),
    [changeRule]
  );
  const handleMinimumInactiveDaysChange = useCallback(
    (value: string) => changeRule('inactiveDays', Number(value)),
    [changeRule]
  );
  const handleActionChange = useCallback(
    (value: string) =>
      setRule({
        ...rule,
        action: value,
        deleteSourceFiles: value === 'delete' && rule.deleteSourceFiles,
      }),
    [rule, setRule]
  );
  const handleEnableThisRuleChange = useCallback(
    (value: boolean) => changeRule('enabled', value),
    [changeRule]
  );
  const handleAlsoDeleteSourceFilesPermanentlyChange = useCallback(
    (value: boolean) => changeRule('deleteSourceFiles', value),
    [changeRule]
  );
  const handleResetRule = useCallback(() => setRule(newRule), [setRule]);
  const handleSubmit33 = useCallback(
    (event: FormEvent) => {
      event.preventDefault();
      request('client', client, 'PUT');
    },
    [client, request]
  );
  const handleEnableCleanupActionsForThisClientChange = useCallback(
    (value: boolean) => changeClient('enabled', value),
    [changeClient]
  );
  const handleIgnoredDownloadsChange = useCallback(
    (value: string) => changeClient('ignoredDownloads', value),
    [changeClient]
  );
  const handleMarkCompletedTorrentsWithNoExternalHardlinksChange = useCallback(
    (value: boolean) => changeClient('unlinkedEnabled', value),
    [changeClient]
  );
  const handleUnlinkedCategoriesToCheckChange = useCallback(
    (value: string) => changeClient('unlinkedCategories', value),
    [changeClient]
  );
  const handleUnlinkedTargetCategoryOrTagChange = useCallback(
    (value: string) => changeClient('unlinkedTarget', value),
    [changeClient]
  );
  const handleApplyATagInsteadOfChangingCategorySupportedClientsOnlyChange =
    useCallback(
      (value: boolean) => changeClient('unlinkedUseTag', value),
      [changeClient]
    );
  const handleIgnoredHardlinkFoldersChange = useCallback(
    (value: string) => changeClient('ignoredLinkRoots', value),
    [changeClient]
  );
  const handleMarkRepeatedlyConfirmedDeadTorrentsChange = useCallback(
    (value: boolean) => changeClient('deadEnabled', value),
    [changeClient]
  );
  const handleDeadTorrentCategoriesToCheckChange = useCallback(
    (value: string) => changeClient('deadCategories', value),
    [changeClient]
  );
  const handleDeadTorrentTargetCategoryOrTagChange = useCallback(
    (value: string) => changeClient('deadTarget', value),
    [changeClient]
  );
  const handleApplyATagInsteadOfChangingCategoryChange = useCallback(
    (value: boolean) => changeClient('deadUseTag', value),
    [changeClient]
  );
  const handleRepeatedObservationsRequiredChange = useCallback(
    (value: string) => changeClient('deadStrikeLimit', Number(value)),
    [changeClient]
  );
  const handleQuarantineOldFilesThatNoClientClaimsChange = useCallback(
    (value: boolean) => changeClient('orphanEnabled', value),
    [changeClient]
  );
  const handleDownloadScanFoldersChange = useCallback(
    (value: string) => changeClient('scanRoots', value),
    [changeClient]
  );
  const handleQuarantineFolderChange = useCallback(
    (value: string) => changeClient('quarantineRoot', value),
    [changeClient]
  );
  const handleExcludedNamesChange = useCallback(
    (value: string) => changeClient('excludePatterns', value),
    [changeClient]
  );
  const handleMinimumOrphanAgeHoursChange = useCallback(
    (value: string) => changeClient('minimumAgeHours', Number(value)),
    [changeClient]
  );
  const handleAutomaticallyPurgeAfterHoursInQuarantineChange = useCallback(
    (value: string) =>
      changeClient('purgeAfterHours', value === '' ? null : Number(value)),
    [changeClient]
  );
  const handleDeleteRule = useCallback(
    (id: number) => request(`rule/${id}`, undefined, 'DELETE'),
    [request]
  );
  const handleRestore = useCallback(
    (id: number) => request(`journal/${id}/restore`),
    [request]
  );
  if (overview.isLoading) {
    return <Alert>Loading download cleanup settings.</Alert>;
  }
  if (overview.isError || !overview.data || !schedule) {
    return (
      <Alert kind="danger">Unable to load download cleanup settings.</Alert>
    );
  }
  return (
    <div className={styles.sections}>
      <Surface component="section" padding="large">
        <Heading level={2}>Download cleanup</Heading>
        <Text>
          Manage seeding limits, identify unlinked or dead torrents, and
          quarantine old files that no client owns. New automation starts
          disabled. Preview checks never move or delete files.
        </Text>
        {overview.data.actionsEnabled ? null : (
          <Alert>
            Automatic actions are off in Automation settings. You can configure
            and preview cleanup while they remain off.
          </Alert>
        )}
        {error ? (
          <Alert kind="danger" role="alert">
            {error}
          </Alert>
        ) : null}
        {message ? <p role="status">{message}</p> : null}
        <form onSubmit={handleSaveSchedule}>
          <div className={styles.grid}>
            <Toggle
              label="Enable scheduled cleanup checks"
              checked={schedule.enabled}
              onChange={handleEnableScheduledCleanupChecksChange}
            />
            <Field
              label="Check interval (minutes)"
              type="number"
              min={5}
              max={1440}
              value={schedule.intervalMinutes}
              onChange={handleCheckIntervalMinutesChange}
            />
          </div>
          <div className={styles.actions}>
            <Button type="submit" isDisabled={busy}>
              Save schedule
            </Button>
            <Button
              isDisabled={busy || !schedule.enabled}
              onPress={handleRunCheck}
            >
              Run scheduled check now
            </Button>
            <Button isDisabled={busy} onPress={refresh}>
              {busy ? 'Checking…' : 'Refresh preview and journal'}
            </Button>
          </div>
        </form>
      </Surface>

      <ConfirmModal
        isOpen={Boolean(confirmation)}
        title={confirmation?.title ?? 'Confirm cleanup'}
        message={
          <>
            <p>{confirmation?.detail}</p>
            {error ? (
              <Alert kind="danger" role="alert">
                {error}
              </Alert>
            ) : null}
          </>
        }
        kind="danger"
        confirmLabel="Confirm action"
        isSpinning={busy}
        onConfirm={handleConfirm}
        onCancel={handleCancel}
      />

      <Surface component="section" padding="large">
        <Heading level={2}>Ordered seeding rules</Heading>
        <Text>
          The first enabled rule matching a torrent wins, even while its limits
          are unmet. Lower priority numbers come first. A rule triggers when its
          ratio and minimum time are met, or its maximum time is met; seeder and
          inactivity guards still apply.
        </Text>
        <ul className={styles.list}>
          {overview.data.rules.map((item) => (
            <SeedingRuleRow
              key={item.id}
              item={item}
              busy={busy}
              onEdit={setRule}
              onDelete={handleDeleteRule}
            />
          ))}
        </ul>
        {overview.data.rules.length ? null : (
          <p>
            No seeding rules yet. Existing client seeding settings still apply.
          </p>
        )}
        <details className={styles.details} open={rule.id > 0 || undefined}>
          <summary>
            {rule.id ? `Editing ${rule.name}` : 'Add a seeding rule'}
          </summary>
          <form onSubmit={saveRule}>
            <div className={styles.grid}>
              <Field
                label="Rule name"
                value={rule.name}
                onChange={handleRuleNameChange}
              />
              <Field
                label="Priority"
                type="number"
                value={rule.priority}
                onChange={handlePriorityChange}
              />
              <Field
                label="Torrent client"
                value={rule.downloadClientId}
                options={[
                  {
                    value: '0',
                    label: 'All torrent clients',
                  },
                  ...options
                    .filter((item) => item.supportsSeeding)
                    .map((item) => ({
                      value: String(item.id),
                      label: item.name,
                    })),
                ]}
                onChange={handleTorrentClientChange}
              />
              <Field
                label="Categories"
                value={rule.categories}
                hint="Required. Separate exact category names with commas or new lines."
                onChange={handleCategoriesChange}
              />
              <Field
                label="Tracker domains"
                value={rule.trackerPatterns}
                hint="Optional domains, such as tracker.example.org. Subdomains also match."
                onChange={handleTrackerDomainsChange}
              />
              <Field
                label="Any of these tags"
                value={rule.tagsAny}
                onChange={handleAnyOfTheseTagsChange}
              />
              <Field
                label="All of these tags"
                value={rule.tagsAll}
                onChange={handleAllOfTheseTagsChange}
              />
              <Field
                label="Torrent privacy"
                value={rule.privacy}
                options={[
                  {
                    value: 'public',
                    label: 'Public only',
                  },
                  {
                    value: 'private',
                    label: 'Private only',
                  },
                  {
                    value: 'all',
                    label: 'Public and private',
                  },
                ]}
                hint="Unknown privacy always holds."
                onChange={handleTorrentPrivacyChange}
              />
              <Field
                label="Target ratio"
                type="number"
                min={-1}
                value={rule.maxRatio}
                hint="Use -1 to disable the ratio threshold."
                onChange={handleTargetRatioChange}
              />
              <Field
                label="Minimum seeding hours for ratio"
                type="number"
                min={0}
                value={rule.minSeedHours}
                onChange={handleMinimumSeedingHoursForRatioChange}
              />
              <Field
                label="Maximum seeding hours"
                type="number"
                min={-1}
                value={rule.maxSeedHours}
                hint="Use -1 to disable the maximum time threshold."
                onChange={handleMaximumSeedingHoursChange}
              />
              <Field
                label="Minimum seeders"
                type="number"
                min={0}
                value={rule.minSeeders}
                hint="0 disables this guard. Unknown counts hold when enabled."
                onChange={handleMinimumSeedersChange}
              />
              <Field
                label="Minimum inactive days"
                type="number"
                min={-1}
                value={rule.inactiveDays}
                hint="Use -1 to disable. Clients without last-activity data hold when enabled."
                onChange={handleMinimumInactiveDaysChange}
              />
              <Field
                label="Action"
                value={rule.action}
                options={[
                  {
                    value: 'stop',
                    label: 'Stop seeding',
                  },
                  {
                    value: 'delete',
                    label: 'Remove torrent from client',
                  },
                ]}
                onChange={handleActionChange}
              />
              <Toggle
                label="Enable this rule"
                checked={rule.enabled}
                onChange={handleEnableThisRuleChange}
              />
              {rule.action === 'delete' ? (
                <Toggle
                  label="Also delete source files permanently"
                  checked={rule.deleteSourceFiles}
                  onChange={handleAlsoDeleteSourceFilesPermanentlyChange}
                />
              ) : null}
            </div>
            {rule.deleteSourceFiles ? (
              <Alert kind="warning">
                Source deletion requires explicit scan folders, complete client
                inventories, and no hardlinks or pending import. It cannot be
                restored from quarantine.
              </Alert>
            ) : null}
            <div className={styles.actions}>
              <Button type="submit" isDisabled={busy}>
                Save seeding rule
              </Button>
              <Button isDisabled={busy} onPress={handleResetRule}>
                Reset editor
              </Button>
            </div>
          </form>
        </details>
      </Surface>

      <Surface component="section" padding="large">
        <Heading level={2}>Client cleanup settings</Heading>
        <Text>
          Choose a client, then enable the features you want. Orphan checks
          consider all enabled clients, including their other categories.
        </Text>
        <Field
          label="Download client"
          value={client.downloadClientId}
          options={[
            {
              value: '0',
              label: 'Choose a client',
            },
            ...options
              .filter((item) => item.supportsInventory)
              .map((item) => ({
                value: String(item.id),
                label: item.name,
              })),
          ]}
          onChange={selectClient}
        />
        {client.downloadClientId > 0 ? (
          <form onSubmit={handleSubmit33}>
            <div className={styles.actions}>
              <Toggle
                label="Enable cleanup actions for this client"
                checked={client.enabled}
                onChange={handleEnableCleanupActionsForThisClientChange}
              />
            </div>
            <Field
              label="Ignored downloads"
              type="textarea"
              value={client.ignoredDownloads}
              hint="Exact torrent hashes or titles, separated by commas or new lines."
              onChange={handleIgnoredDownloadsChange}
            />
            {options.find((item) => item.id === client.downloadClientId)
              ?.supportsSeeding ? (
              <>
                <details className={styles.details}>
                  <summary>Unlinked downloads</summary>
                  <Toggle
                    label="Mark completed torrents with no external hardlinks"
                    checked={client.unlinkedEnabled}
                    onChange={
                      handleMarkCompletedTorrentsWithNoExternalHardlinksChange
                    }
                  />
                  <div className={styles.grid}>
                    <Field
                      label="Unlinked categories to check"
                      value={client.unlinkedCategories}
                      onChange={handleUnlinkedCategoriesToCheckChange}
                    />
                    <Field
                      label="Unlinked target category or tag"
                      value={client.unlinkedTarget}
                      onChange={handleUnlinkedTargetCategoryOrTagChange}
                    />
                    <Toggle
                      label="Apply a tag instead of changing category (supported clients only)"
                      checked={client.unlinkedUseTag}
                      onChange={
                        handleApplyATagInsteadOfChangingCategorySupportedClientsOnlyChange
                      }
                    />
                    <Field
                      label="Ignored hardlink folders"
                      type="textarea"
                      value={client.ignoredLinkRoots}
                      hint="Optional cross-seed folders, one absolute path per line. Library folders cannot be ignored."
                      onChange={handleIgnoredHardlinkFoldersChange}
                    />
                  </div>
                </details>
                <details className={styles.details}>
                  <summary>Dead torrents</summary>
                  <Toggle
                    label="Mark repeatedly confirmed dead torrents"
                    checked={client.deadEnabled}
                    onChange={handleMarkRepeatedlyConfirmedDeadTorrentsChange}
                  />
                  <div className={styles.grid}>
                    <Field
                      label="Dead-torrent categories to check"
                      value={client.deadCategories}
                      onChange={handleDeadTorrentCategoriesToCheckChange}
                    />
                    <Field
                      label="Dead-torrent target category or tag"
                      value={client.deadTarget}
                      onChange={handleDeadTorrentTargetCategoryOrTagChange}
                    />
                    <Toggle
                      label="Apply a tag instead of changing category"
                      checked={client.deadUseTag}
                      onChange={handleApplyATagInsteadOfChangingCategoryChange}
                    />
                    <Field
                      label="Repeated observations required"
                      type="number"
                      min={3}
                      max={100}
                      value={client.deadStrikeLimit}
                      hint="One observation per scheduled interval. Preview does not add strikes."
                      onChange={handleRepeatedObservationsRequiredChange}
                    />
                  </div>
                </details>
              </>
            ) : null}
            <details className={styles.details}>
              <summary>Orphan files and quarantine</summary>
              <Toggle
                label="Quarantine old files that no client claims"
                checked={client.orphanEnabled}
                onChange={handleQuarantineOldFilesThatNoClientClaimsChange}
              />
              <div className={styles.grid}>
                <Field
                  label="Download scan folders"
                  type="textarea"
                  value={client.scanRoots}
                  hint="Existing absolute local paths, one per line. Also required for seeding-rule source deletion. Folders must not overlap any other scan, quarantine, or library folder."
                  onChange={handleDownloadScanFoldersChange}
                />
                <Field
                  label="Quarantine folder"
                  value={client.quarantineRoot}
                  hint="An existing, separate folder on the same filesystem. Content moves here before deletion."
                  onChange={handleQuarantineFolderChange}
                />
                <Field
                  label="Excluded names"
                  type="textarea"
                  value={client.excludePatterns}
                  hint="Name patterns such as *.keep or important*. Matching folders and files stay protected."
                  onChange={handleExcludedNamesChange}
                />
                <Field
                  label="Minimum orphan age (hours)"
                  type="number"
                  min={1}
                  value={client.minimumAgeHours}
                  onChange={handleMinimumOrphanAgeHoursChange}
                />
                <Field
                  label="Automatically purge after hours in quarantine"
                  type="number"
                  min={24}
                  value={client.purgeAfterHours}
                  hint="Leave empty to keep quarantined files until you review them. Minimum 24 hours when enabled."
                  onChange={
                    handleAutomaticallyPurgeAfterHoursInQuarantineChange
                  }
                />
              </div>
            </details>
            <div className={styles.actions}>
              <Button type="submit" isDisabled={busy}>
                Save client cleanup settings
              </Button>
            </div>
          </form>
        ) : null}
      </Surface>

      <Surface component="section" padding="large">
        <Heading level={2}>Cleanup preview</Heading>
        {preview ? (
          <>
            <p>
              Checked {new Date(preview.generatedAt).toLocaleString()}.{' '}
              {preview.actionsEnabled
                ? 'Automatic actions enabled.'
                : 'Automatic actions disabled.'}
            </p>
            {preview.connectivityUnavailable ? (
              <Alert kind="warning">
                The Internet connectivity check is holding cleanup.
              </Alert>
            ) : null}
            {preview.clients
              .filter((item) => !item.available)
              .map((item) => (
                <Alert key={item.downloadClientId} kind="warning">
                  {item.name}: {item.error}
                </Alert>
              ))}
            {preview.candidates.length ? null : (
              <Text>
                No matching cleanup candidates. Configure a client and explicit
                categories or scan folders above.
              </Text>
            )}
            <ul className={styles.list}>
              {preview.candidates.map((item) => (
                <CleanupCandidateRow
                  key={item.key}
                  item={item}
                  busy={busy}
                  onConfirm={setConfirmation}
                />
              ))}
            </ul>
          </>
        ) : (
          <Text>
            Refresh the preview to inspect current client state, candidate
            actions, and holds.
          </Text>
        )}
      </Surface>

      <Surface component="section" padding="large">
        <Heading level={2}>Cleanup journal and quarantine</Heading>
        <Text>
          Requested operations and observed outcomes are recorded separately.
          Use Needs attention to find quarantined files and unresolved
          operations from any date. Quarantined files remain restorable until
          permanently purged.
        </Text>
        <label className={styles.field}>
          <span>Journal view</span>
          <select
            value={pendingOnly ? 'pending' : 'all'}
            onChange={handleJournalModeChange}
          >
            <option value="all">All operations</option>
            <option value="pending">Needs attention and quarantine</option>
          </select>
        </label>
        <div className={styles.actions}>
          <Button isDisabled={journal.isLoading} onPress={handleLatestJournal}>
            Latest records
          </Button>
          <Button
            isDisabled={journal.isLoading || journalCursors.length < 2}
            onPress={handleNewerJournal}
          >
            Newer records
          </Button>
          <Button
            isDisabled={journal.isLoading || (journal.data?.length ?? 0) < 50}
            onPress={handleOlderJournal}
          >
            Older records
          </Button>
        </div>
        {journal.isError ? (
          <Alert kind="danger">Unable to load the cleanup journal.</Alert>
        ) : null}
        {journal.data?.length ? null : <p>No cleanup operations recorded.</p>}
        <ul className={styles.list}>
          {journal.data?.map((item) => (
            <CleanupJournalRow
              key={item.id}
              item={item}
              busy={busy}
              purgeEnabled={schedule.enabled && overview.data.actionsEnabled}
              onRestore={handleRestore}
              onConfirm={setConfirmation}
            />
          ))}
        </ul>
      </Surface>
    </div>
  );
}
export default HygieneCleanup;
