---
title: Locate title text before punctuation cleanup
author: SixtyAteWhiskey
date: 2026-11-30
branch: codex/cleanuparr-parity
id: l-d5634646
scope: repo
status: active
src: agent
touches:
  - src/NzbDrone.Core.Test/ParserTests/ParserFixture.cs
  - src/NzbDrone.Core/Movies/Parser/Parser.cs
---

## Decided

Locate the matched movie-title text in the release string before stripping punctuation. Regex match offsets belong to the simplified input that produced them and cannot safely index a separately transformed release string. Keep the year, release group, and remaining release metadata intact.

## Tried and ruled out

A production log review initially looked like ordinary rejected input. A synthetic title with several pipe-separated sections reproduced a null parse and an out-of-range removal through the running API. Removing punctuation first had shortened the target string while the captured title retained its earlier span. Clamping that span would suppress the exception while still cutting the wrong metadata, so the fix finds the actual text instead.

## Watch out

Do not copy real library titles or filenames into regression fixtures. Test both a valid parsed result and retained year/release metadata. A clean health endpoint alone does not reveal historical parser failures; inspect application logs during a release review and distinguish old errors from new failures after deployment.

In the code: `src/NzbDrone.Core/Movies/Parser/Parser.cs`, `src/NzbDrone.Core.Test/ParserTests/ParserFixture.cs`, and `GET /api/v3/parse?title=...`. The focused parser suite and a disposable before/after HTTP proof exercise this case.
