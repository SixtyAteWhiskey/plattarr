---
title: Give live proofs ownership of automatic search settings
author: SixtyAteWhiskey
date: 2026-11-30
branch: codex/cleanuparr-parity
id: l-469bf689
scope: repo
status: active
src: agent
touches:
  - ".github/workflows/image.yml"
  - README.md
  - docs/download-cleanup.md
  - docs/first-run.md
  - docs/hygiene-parity-2026-11-23.md
  - docs/proactive-search.md
  - frontend/src/Activity/Hygiene/Hygiene.tsx
  - frontend/src/Activity/Hygiene/HygieneActivity.tsx
  - frontend/src/Activity/Hygiene/HygieneCleanup.css
  - frontend/src/Activity/Hygiene/HygieneCleanup.css.d.ts
---

## Decided
Disposable recovery proofs explicitly enable automatic searching for their run and restore the prior setting afterward. Preview proofs compare history for the scope being previewed, because unrelated disabled schedules can still record their startup attempts.

## Tried and ruled out
The recovery proof removed and blocklisted its synthetic failed download correctly but never observed a replacement. A preceding search proof had intentionally left the new search master switch off, which correctly held the replacement command. Separately, comparing all search history incorrectly attributed an unrelated disabled startup run to a read-only preview. Neither failure justified weakening the product's gates or making previews write state.

## Watch out
An empty media library is not a fresh configuration. Reusing a disposable database carries master switches, pending commands, and old recovery records across proofs. Give each proof explicit configuration ownership or start a fresh instance. Keep real strike intervals and actual native replacement handling in the recovery proof.

In the code: tools/liveproof/hygiene_recovery.py, tools/liveproof/search_cycles.py, HygieneSearchRunner, and CommandQueue.
