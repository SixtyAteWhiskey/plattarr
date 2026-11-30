# Hygiene and Cleanuparr capability review

Updated 2026-11-30. Hygiene now covers queue recovery, content protection,
proactive search cycles, completed-download retention, orphan quarantine,
notifications, and statistics inside Plattarr's Movie, TV, and Music modules.
This is a capability review, not a claim of identical configuration or a
side-by-side executable conformance test.

The comparison uses Cleanuparr's official [Queue Cleaner](https://cleanuparr.github.io/docs/configuration/queue-cleaner/),
[Seeker](https://cleanuparr.github.io/docs/configuration/seeker/),
[Download Cleaner](https://cleanuparr.github.io/docs/configuration/download-cleaner/),
and [client capability matrix](https://cleanuparr.github.io/docs/supported-apps/).

| Area | Implemented behavior | Boundaries |
| --- | --- | --- |
| Queue rules | Persistent, spaced strikes for failures, import blocks, metadata, stalled/slow downloads, and cumulative instability. Named, ordered ranges; per-media/client/privacy scope; ignore filters; progress resets; New/Upgrade/All selection. | Specific scope holds cannot fall back to a broader removal rule. New/Upgrade classification requires an unambiguous Movie/TV file state; Music uses All. |
| Recovery | Optional resume attempts below the error strike limit; Movie/TV/Music import rescue with exact media identity, settling observations, attempt limits, and later history confirmation. | Import rescue cannot overwrite an existing file or guess at rejected or ambiguous candidates. |
| Private and unmatched jobs | Default private hold, explicit removal/category/keep-in-client choices, and opt-in processing of queue items without media identity. | Unknown privacy holds. Keeping a private job still requires a media match for blocklisting; unmatched removal cannot invent a replacement search. |
| Connectivity | Optional public HTTP(S) connectivity probe and downloader network status; strikes and automatic work pause on failures; fresh checks precede actions. | Redirects, private destinations, credentials in the URL, and oversized responses are rejected by the probe. |
| Content protection | Shared or per-media allow/blocklists from inline patterns, local files, or public URLs; whole-job removal or verified file deselection; qBittorrent exclusion synchronization. | SABnzbd archive entries cannot prove unpacked allowlist safety. Unknown file identities or priorities hold changes. |
| Proactive search | Six independent missing/upgrade scopes, persistent cycles, preview/reset, dry-run isolation, tag/grace/quiet-hour filters, weighted selection, TV season/episode units, and no-grab rests. | Native indexer failures and zero-query runs do not advance no-grab rest or cooldown. Manual searches retain their own behavior. |
| Replacement priority | Per-media native blocklist/replacement handling, serialized automatic searches, replacement priority, and rotation between media kinds. | Existing failure and retry protections still apply; a queued command is not a confirmed grab. |
| Seeding retention | Ordered category/tracker/tag/privacy rules with ratio/time criteria, minimum seeders/inactivity, stop or remove, and separately enabled source deletion. | Missing required metrics hold the action. Removing a torrent does not imply its files were deleted; those outcomes are recorded separately. |
| Unlinked/dead torrents | Hardlink-aware unlinked detection, optional ignored cross-seed folders, repeated spaced dead observations, category/tag marking. | Marking itself does not delete data. Unknown seeder counts do not count as zero; overlapping ignored folders cannot double-count links. |
| Orphan cleanup | Complete cross-client ownership checks, protected library/application paths, age/exclusion guards, atomic same-filesystem quarantine, manifest verification, restore, and separately enabled purge. | Symlinks, unknown identity, hardlinks, unreadable paths, changed content, and conflicting ownership hold destructive work. Purge never recursively deletes unrecorded files. |
| Visibility | Durable event and recovery journals, SQL pagination/statistics, searchable cycle outcomes, readiness/liveness endpoints, and selected event notifications through eight providers. | Public health endpoints expose status only. Detailed health requires authentication. Dry runs never notify; ambiguous delivery is not blindly repeated. |
| Download clients | qBittorrent, SABnzbd, Deluge, Transmission, rTorrent, and uTorrent adapters with explicit inventory/file/transfer capabilities. | rTorrent lacks confirmed seeders/activity through this adapter; supported Transmission versions supply labels. Client-specific uncertainty is shown as a hold. |
| Scheduling | Independent queue, content, cleanup, and exclusion-sync timing: existing behavior, repeat intervals from 5 seconds to 7 days, or Quartz calendar expressions. Proactive search accepts 2–1440 minute intervals. | Calendar expressions use the server time zone. Durable claims coalesce missed times; existing enable switches, action gates, and strike spacing still apply. |

## Integration differences

Plattarr operates on its own three native media modules. External Arr servers
and additional media applications are outside this integration. Advanced job
schedules use Quartz expression parsing and Plattarr's native command queue.
Queue and content checks wait for a completed downloader refresh; they cannot
earn new strikes from a stale cached snapshot. Interrupted journal entries can
finish between scheduled checks. See [Automatic schedules](automatic-schedules.md)
for examples and restart behavior.

Default-off controls protect newly introduced behavior. Installing this build does
not enable orphan scanning/purge, unmapped processing, error resume, new upgrade
schedules, notification subscriptions, or additional source deletion. Existing
rules and schedules retain their stored settings through migrations.

## Verification

Regression fixtures cover persisted migrations, ordered rules, private keep,
per-media policies, native search execution and failures, client protocols,
notification delivery, queue responsiveness, filesystem recovery, independent
schedules, concurrent claims, cron time zones, and durable restart behavior.
Disposable HTTP proofs exercise 21 reporting checks, 13 search-cycle checks,
and 13 cleanup checks against a running application. Browser checks cover actual
notification/rule/content saves, keyboard activation, and old quarantine records
through paginated history at desktop and phone widths.
Another 15 HTTP checks exercise custom schedules; a process restart preserves due
times and the next execution. Desktop and phone schedule forms verify successful
saves, accessible labels, and visible validation errors without partial writes.

These fixture-based checks do not claim live accounts on every external provider
or every downloader version. Release CI and production verification remain
required for each published image. See [Proactive search](proactive-search.md)
and [Download cleanup](download-cleanup.md) for operation and recovery details.
