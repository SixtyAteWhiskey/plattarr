# syntax=docker/dockerfile:1.7
#
# Plattarr image. Phase 0: Radarr `develop` with Plattarr branding, port 7880,
# and upstream error reporting and analytics turned off.
#
# The .NET and Node stages run on the build host's architecture and
# cross-compile for the target, so only the small runtime stage runs under QEMU.

# Keep the SDK version aligned with global.json. The image workflow uses these
# same build arguments.
ARG DOTNET_SDK_VERSION=10.0.404
ARG NODE_VERSION=24
ARG ALPINE_VERSION=3.22

# The packaged probe omits extract_extradata, which VC-1 transport streams need
# to initialize their decoder. Rebuild the same patched sources with that filter.
FROM alpine:${ALPINE_VERSION} AS media-probe
RUN apk add --no-cache bash build-base curl meson nasm pkgconf python3 xz
COPY tools/ffprobe/ /src/ffprobe/
RUN bash /src/ffprobe/build.sh \
 && python3 /src/ffprobe/smoke.py --ffprobe /out/ffprobe

# ---------------------------------------------------------------------------
# Frontend: webpack writes to _output/UI
# ---------------------------------------------------------------------------
FROM --platform=$BUILDPLATFORM node:${NODE_VERSION}-alpine AS frontend
WORKDIR /src
COPY package.json yarn.lock .yarnrc tsconfig.json ./
RUN yarn install --frozen-lockfile --network-timeout 120000
COPY frontend/ frontend/
RUN yarn run build --env production

# ---------------------------------------------------------------------------
# Backend: self-contained publish for the target musl RID
# ---------------------------------------------------------------------------
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:${DOTNET_SDK_VERSION} AS backend
ARG TARGETARCH
ARG PLATTARR_VERSION=""
WORKDIR /src
COPY . .

# build.sh reads RADARRVERSION to stamp AssemblyVersion. Empty keeps 10.0.0.*.
ENV RADARRVERSION=${PLATTARR_VERSION}

RUN case "${TARGETARCH}" in \
      amd64) echo linux-musl-x64   > /tmp/rid ;; \
      arm64) echo linux-musl-arm64 > /tmp/rid ;; \
      *) echo "Unsupported TARGETARCH: ${TARGETARCH}" >&2; exit 1 ;; \
    esac

# --backend deletes _output/, so the UI is copied in afterward.
RUN ./build.sh --backend -f net10.0 -r "$(cat /tmp/rid)"
COPY --from=frontend /src/_output/UI _output/UI
RUN ./build.sh --packages -f net10.0 -r "$(cat /tmp/rid)" \
 && mkdir -p /out \
 && cp -r "_artifacts/$(cat /tmp/rid)/net10.0/Radarr" /out/bin
RUN dotnet publish tools/CoverSmoke/CoverSmoke.csproj \
      -c Release -f net10.0 -r "$(cat /tmp/rid)" --self-contained true \
      -p:RunAnalyzers=false -p:TreatWarningsAsErrors=false \
      -o /out/cover-smoke

# ---------------------------------------------------------------------------
# Runtime
# ---------------------------------------------------------------------------
FROM alpine:${ALPINE_VERSION} AS runtime
ARG PLATTARR_VERSION=""

# Base tags can lag the distribution's security fixes. Refresh installed packages
# and require the patched OpenSSL revision on both supported architectures.
RUN apk upgrade --no-cache \
 && apk add --no-cache \
      ca-certificates \
      icu-libs \
      'libcrypto3>=3.5.9-r2' \
      'libssl3>=3.5.9-r2' \
      shadow \
      sqlite-libs \
      su-exec \
      tzdata \
 && addgroup -g 1000 plattarr \
 && adduser -D -H -u 1000 -G plattarr -h /config plattarr

# Radarr reads ../package_info only when its folder is named "bin".
# UpdateMethod=Docker disables the in-app updater, which would otherwise
# replace this build with upstream Radarr.
COPY --from=backend /out/bin /app/bin
COPY --from=media-probe /out/ffprobe /app/bin/ffprobe

# Keep probes executable by the unprivileged app user, including any native
# package copies. Verify both execution and the required header extraction filter.
RUN find /app/bin -name ffprobe -exec chmod a+x {} + \
 && test -x /app/bin/ffprobe \
 && su-exec nobody /app/bin/ffprobe -version > /dev/null \
 && su-exec nobody /app/bin/ffprobe -hide_banner -bsfs | grep -Fx extract_extradata

RUN printf 'PackageVersion=%s\nPackageAuthor=Plattarr\nUpdateMethod=Docker\nBranch=develop\n' \
      "${PLATTARR_VERSION:-dev}" > /app/package_info

COPY docker/entrypoint.sh /entrypoint.sh
RUN chmod 0755 /entrypoint.sh

ENV PUID=1000 \
    PGID=1000 \
    UMASK=002 \
    TZ=Etc/UTC

VOLUME ["/config"]
EXPOSE 7880

HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
  CMD wget -qO- http://127.0.0.1:7880/ping || exit 1

ENTRYPOINT ["/entrypoint.sh"]

# CI runs this target with the same runtime files as the completed image.
FROM runtime AS cover-smoke
COPY --from=backend /out/cover-smoke/CoverSmoke /app/bin/CoverSmoke
COPY --from=backend /out/cover-smoke/CoverSmoke.dll /app/bin/CoverSmoke.dll
COPY --from=backend /out/cover-smoke/CoverSmoke.deps.json /app/bin/CoverSmoke.deps.json
COPY --from=backend /out/cover-smoke/CoverSmoke.runtimeconfig.json /app/bin/CoverSmoke.runtimeconfig.json

# Keep a plain `docker build` equivalent to the production runtime target.
FROM runtime AS final
