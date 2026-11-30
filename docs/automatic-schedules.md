# Automatic Hygiene schedules

Open **Hygiene → Automation → Automatic schedules → Configure job schedules**.
Queue recovery, content inspection, download cleanup, and qBittorrent exclusion
synchronization each have their own timing control. Installing an update keeps
existing behavior until you save a custom schedule.

Choose **Keep existing timing** to follow normal queue refreshes, the interval
in Download cleanup, or the hourly exclusion-sync task. Choose **Repeat interval**
for a delay from 5 seconds to 7 days. Enter seconds: 300 means five minutes and
3600 means one hour.

**Calendar schedule** accepts Quartz cron expressions with seconds, minutes,
hours, day of month, month, day of week, and an optional year. Examples:

| Expression | Timing |
| --- | --- |
| `0 0/5 * ? * * *` | Every five minutes |
| `0 30 3 ? * * *` | Every day at 03:30 |
| `0 0 9 ? * MON-FRI *` | Weekdays at 09:00 |

Calendar timing uses the server time zone shown in the form. It is separate
from your browser's time zone; the next saved execution time displays in your
browser's local time. Hash-based `H` expressions use a stable key for each job.
Invalid expressions and expressions with no future match are rejected before
any settings change.

Saving a changed schedule starts its interval or calendar calculation from the
save time. Saving unchanged timing preserves its existing due time. Execution
claims persist across restarts. Several missed times combine into one run after
startup; they do not create a backlog. A running command is not duplicated.
Failed downloader refreshes retry unclaimed work with a 30-second minimum delay.

Feature switches, action permissions, connectivity holds, and minimum strike
spacing still apply. Queue recovery and content inspection wait for a completed
downloader refresh. An interrupted journal entry can finish between scheduled
checks so it is not stranded midway through recovery. Disabled features wait
until enabled. A manual cleanup or exclusion-sync request bypasses timing;
the feature's existing safety checks still apply.

The six [proactive search](proactive-search.md) scopes retain separate minute
intervals from 2 to 1440 minutes, along with their cycle and quiet-hour controls.
