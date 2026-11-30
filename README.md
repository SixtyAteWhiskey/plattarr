# Plattarr

Plattarr brings movie, TV, and music management together with indexer and
download-client management in one self-hosted application. It is built from
Radarr and incorporates code from Prowlarr, Sonarr, and Lidarr.

**Project status:** Movies, TV, Music, the shared media workflows, and the
Radarr/Sonarr compatibility routes used by Seerr are implemented. The
multi-architecture container is in production use. See the
[November production baseline](docs/release-2026-11-23.md) for release scope and
verification requirements. The `develop` image is a moving build; pin the image
revision recorded in a reviewed release for production.

Hygiene combines queue recovery, per-media content protection, search cycles,
seeding retention, orphan quarantine, custom job schedules, and activity reporting. See the
[current capability comparison](docs/hygiene-parity-2026-11-23.md) for supported
clients, safeguards, and integration boundaries before replacing an existing
cleanup service.

## Run with Docker Compose

The image is published to GitHub Container Registry for `linux/amd64` and
`linux/arm64`:

```yaml
services:
  plattarr:
    image: ghcr.io/sixtyatewhiskey/plattarr:develop
    container_name: plattarr
    environment:
      PUID: 1000
      PGID: 1000
      UMASK: "002"
      TZ: Etc/UTC
    volumes:
      - ./config:/config
      - /srv/media:/data
    network_mode: host
    restart: unless-stopped
```

Keep downloads and media under the same `/data` mount so imports can use
hardlinks and atomic moves. Use a new `/config` directory: Plattarr has its own
database and migrations, so an existing Radarr, Sonarr, or Lidarr config must
not be reused. On a fresh install, the application listens on `127.0.0.1:7880`
until you configure authentication. This Linux host-network example lets you
open it locally or through an SSH tunnel without exposing first-run setup to
the network. See the [first-run guide](docs/first-run.md) before changing the
bind address or publishing a port.

## Development

See [CONTRIBUTING.md](CONTRIBUTING.md) for local setup and verification
commands. Project-specific implementation notes are in
[`docs/module-interface.md`](docs/module-interface.md) and
[`docs/importer.md`](docs/importer.md). The `tools/liveproof` scripts exercise
API behavior against a local or scratch instance; do not point them at a
production service.

The current performance and code-cleanup work is tracked in the
[`refactoring plan`](docs/refactoring-plan.md).

API clients should handle HTTP 429 responses and follow the `Retry-After`
header; see [API rate limits](docs/api-rate-limits.md).

## Upstream and license

Plattarr is not affiliated with or supported by the Radarr, Prowlarr, Sonarr,
or Lidarr teams. It is licensed under the [GNU GPL v3](LICENSE). Upstream
copyright notices are retained in the source.
