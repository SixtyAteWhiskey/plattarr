# Download cleanup

Open **Hygiene → Download cleanup** to manage completed torrents and review old
unclaimed files. Use **Refresh preview and journal** before enabling automation.
A preview reads client state and filesystem metadata; it never moves files,
changes categories, or adds dead-torrent strikes.

Three controls must permit an automatic action: Hygiene's global automatic-action
switch, the cleanup schedule, and the selected client's cleanup switch. Seeding,
unlinked, dead-torrent, and orphan policies also require their own configuration.
New settings start disabled. Existing downloader seeding settings still apply.

## Seeding rules

Rules are ordered by priority, then their saved ID. The first enabled rule that
matches the client, category, tracker domains, tags, and privacy scope wins.
A later rule cannot bypass a first rule whose limits have not been reached.
Categories are explicit; an empty category list does not mean every torrent.

A rule reaches its limit when either:

- Its ratio **and** minimum seeding duration are reached.
- Its maximum seeding duration is reached.

Minimum seeders and inactivity requirements apply to both alternatives. A missing
required metric holds the action. Unknown privacy always holds seeding actions.
Use `-1` to turn off ratio, maximum duration, or inactivity criteria. At least one
of ratio or maximum duration must remain enabled.

**Stop seeding** retains the torrent and its files. **Remove torrent from client**
retains source files unless the separate source-deletion option is enabled.
Permanent source deletion also requires an explicit local scan folder, complete
inventories from every enabled client, no overlapping client ownership, no
hardlinks, and no pending Plattarr import or recovery. It does not use quarantine.
The journal distinguishes client removal from observed source-file deletion.
Use **Older**, **Newer**, or **Latest** to page through records, and **Needs attention**
to find outstanding recovery work, including older quarantined items.

## Unlinked and dead torrents

Unlinked detection inspects every file in a completed torrent's local content
path. Hardlinks outside optional ignored cross-seed folders protect the torrent.
Library and application folders cannot be ignored. Empty, inaccessible, or
unverifiable file inventories hold the action. A target tag or category marks
the result; this feature does not itself remove the torrent or its files.

Dead detection requires repeated observations of zero seeders or an unregistered
tracker. Unknown seeder counts do not count as zero. At least three observations
are required, with no more than one per configured cleanup interval. Preview
never adds observations. A confirmed healthy observation resets the count;
unavailable clients preserve it. The target is a configured category or tag.

## Orphan quarantine

Configure existing absolute local download scan folders and a separate existing
quarantine folder. Enter paths one per line. Scan and quarantine folders must
not overlap, including folders configured for other clients. Filesystem roots,
library roots, application folders, symlinks, and junctions are protected.
Remote client paths need working remote path mappings first.

The scan considers immediate entries inside each download folder and checks all
their descendants. Every enabled client must provide a complete, unfiltered
inventory. Jobs in another application's category still protect their paths.
Hardlinks, exclusion patterns, recent modification times, missing file identity,
and unreadable content all hold the move. SABnzbd's temporary directory is
protected; its completed directory is protected during post-processing.

Quarantine uses an atomic move on the same filesystem. It does not fall back to
copying and deleting across volumes. A durable record and metadata manifest are
saved before moving anything. After interruption, Plattarr checks both recorded
paths instead of blindly replaying a move.

**Restore files** returns intact content to its original path without overwriting
anything. **Permanently delete** requires confirmation and repeats the ownership,
identity, and hardlink checks. Unexpected new or modified files stop purge.
Only verified files and then empty directories are removed; purge never recursively
deletes unrecorded content. Automatic purge is off unless a retention period of
at least 24 hours is explicitly configured.

Removing a download client removes its associated cleanup settings and scoped
seeding rules while retaining the journal. If a recorded folder is no longer
configured, use the journal's original and quarantine paths for manual recovery.

## Client capabilities

qBittorrent, Deluge, Transmission, rTorrent, and uTorrent provide unfiltered
torrent inventories, stop/start, file selection, and category operations.
qBittorrent and supported Transmission versions also provide tags. SABnzbd
provides history and directory ownership for orphan protection, alongside its
existing queue/content capabilities; torrent seeding rules do not apply to it.

Not every client reports every metric. rTorrent cannot currently confirm seeder
counts or last activity through this adapter, so rules requiring those values
hold. rTorrent and uTorrent duration derives from completion time when a native
active-seeding counter is unavailable. The preview explains holds; it does not
substitute zero for an unknown value.

## Isolated verification

`tools/liveproof/download_cleanup.py` requires an empty loopback Plattarr instance
and creates only disposable client fixtures and temporary files. Its checks cover
stopping, removal without source deletion, native hardlinks, ownership in other
categories, unavailable inventories, quarantine, non-overwriting restore, changed
content, explicit purge confirmation, and preservation of unrelated content.
It refuses instances with media, indexers, download clients, or cleanup rules.
