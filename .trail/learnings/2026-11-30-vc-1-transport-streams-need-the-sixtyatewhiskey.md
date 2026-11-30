---
title: VC-1 transport streams need the probe header extraction filter
author: SixtyAteWhiskey
date: 2026-11-30
branch: fix/video-media-inspection
id: l-5c0871eb
scope: repo
status: active
src: agent
touches:
  - ".github/workflows/image.yml"
  - Dockerfile
---

## Decided
Container ffprobe must include extract_extradata. The packaged probe can recognize in-band VC-1 sequence and entry-point headers but cannot initialize the decoder without extracting them into extradata. Rebuild the pinned Openur sources with this filter while retaining its media-detection patches and dav1d configuration. Keep the completed-image synthetic regression when returning to a fixed upstream package.

## Tried and ruled out
Larger probe buffers and analysis duration, a single decoding thread, and format-only output all failed. The decoder was already compiled in. A standard probe and a controlled build with extract_extradata both inspected the same original file successfully. The latest upstream package inspected during diagnosis also omitted the filter. Remuxing or repairing a healthy media file would hide the packaging defect.

## Watch out
A working version command and a listed VC-1 decoder do not prove transport-stream inspection works. Test actual in-band headers. Private media paths, filenames, and extracted bytes must never become fixtures or public logs; generate a synthetic header-only transport stream instead. The override is container-specific until upstream fixes its package.

In the code: Dockerfile, tools/ffprobe/build.sh, tools/ffprobe/smoke.py. Source baseline: Openur.FFprobeStatic 9.0.2.508, FFmpeg n9.0.2. Regression command: python3 tools/ffprobe/smoke.py --image plattarr:local.
