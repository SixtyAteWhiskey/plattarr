# Proactive search

Open **Hygiene → Proactive search**. Movies, TV, and Music each have separate
missing-item and upgrade schedules. Every run selects at most one search unit;
normal indexer selection and release-quality rules still decide what to grab.
A queued command is not evidence that a release was downloaded or imported.

## Schedules and limits

The search master switch controls automatic replacement and proactive searches.
Each of the six proactive scopes also has its own enabled switch and interval
(2–1440 minutes). Existing Movie missing-search settings are retained; new TV
and Music upgrade schedules default off. Changing settings updates the native
scheduler without immediately dispatching a search.

Each scope has an active-download limit (0–100) and a recent-grab window
(0–168 hours). Zero disables that individual limit. Active items count by distinct
download ID. Completed and failed jobs do not count. Replacement searches take
priority, and due automatic searches can rotate between media kinds. Automatic
searches are serialized; unrelated commands and explicit manual searches remain
available. Connectivity failures pause automatic work without dropping commands.

## Cycles and selection

Each scope retains its cycle, searched units, and rest periods across restarts.
The page shows searched, remaining, queued, recently grabbed, and resting counts,
the current cycle's start, and the previous cycle's duration. Completing a cycle
waits until the configured minimum cycle time, counted from its start.
**Reset cycle** starts a new cycle and bypasses that wait once; it keeps existing
rest periods. A preview reads current candidates without searching or saving state.

Choose oldest search first, weighted older searches, balanced weighting, random,
newest first, or custom-format-gap weighting. TV and Music draw a parent before
its season/episode or album so a large library under one parent does not dominate
other parents. Quality cutoff and custom-format score are independently selectable
for upgrades. Custom-format weighting favors a larger unmet score gap.

Filters cover monitoring, include/skip tags, release grace, queue membership,
recent grabs, previous search time, and repeated failures. Movies can follow
native availability instead of a separate release grace rule. Music with an
unknown release date can participate when it has known missing tracks.
Quiet hours use the application's local time zone, including overnight ranges.

TV supports episode, season, and automatic units. Specials and airing anime
remain episode searches. A season unit must satisfy the queue, monitoring, and
release safeguards for its selected episodes. Event history distinguishes regular,
daily, anime, and special content.

## Rest, failures, and dry runs

Optional no-grab rest begins after three successful searches find nothing. Rest
increases through 1, 2, 4, and 8 cycles, bounded by the maximum rest days. Resting
items do not prevent cycle completion. Timeouts, failed indexer requests, and
runs that query no indexer do not count as no-grab misses or start a new search
cooldown. Interrupted reservations are recovered without claiming a successful
search or replaying an ambiguous grab.

Dry run maintains separate cycles and history. It does not call indexers, advance
live cycles, or send notifications. Preview, save, run, and reset controls expose
errors and pending states. History supports pagination and scope/content filters.

## Manual searches and compatibility

Manual searches use existing media commands and do not advance proactive cycles.
The interface confirms searches that override retry protection or can search a
whole TV show. Native replacement handling retains its per-media blocklist and
retry protections. The older per-media preview endpoints remain available for
clients, but the Hygiene search endpoints and page provide the full cycle and
policy model.

Proactive searches use minute intervals. Queue recovery, content inspection,
download cleanup, and exclusion synchronization also offer repeat intervals and
Quartz calendar expressions under [Automatic schedules](automatic-schedules.md).
Hygiene manages this application's Movie, TV, and Music libraries.
