#!/usr/bin/env bash
set -euo pipefail

# Keep these sources aligned with Openur.FFprobeStatic 9.0.2.508. Its media
# detection patches and AV1 decoder are retained; only header extraction changes.
mkdir -p /tmp/ffprobe-build /out
cd /tmp/ffprobe-build

fetch() {
    local name=$1 url=$2 checksum=$3
    curl --fail --location --silent --show-error --retry 3 \
        --connect-timeout 20 --max-time 180 "$url" --output "$name"
    echo "$checksum  $name" | sha256sum -c -
}

fetch openur.tar.gz \
    https://api.github.com/repos/Openur/ffprobe-static-build/tarball/0e8056a9bbeabedee51c5a1bcf517c755278c68c \
    9835fb19bb1daa7558b3a2321a4e88c2d1f30cccabe456effdac8b408c23b5e8
fetch ffmpeg.tar.gz \
    https://api.github.com/repos/FFmpeg/FFmpeg/tarball/n9.0.2 \
    f20424606b11f5ec5f3444e5b3e826a9b4f9cb97cddeae71011f2dc86db2a498
fetch dav1d.tar.xz \
    https://download.videolan.org/videolan/dav1d/1.5.4/dav1d-1.5.4.tar.xz \
    686616b7c69eb88d44459391ab25cac13b6647a3b288835c5784e71c1514a5c5

mkdir openur ffmpeg dav1d
tar -xf openur.tar.gz -C openur --strip-components=1
tar -xf ffmpeg.tar.gz -C ffmpeg --strip-components=1
tar -xf dav1d.tar.xz -C dav1d --strip-components=1
export FFMPEG_VERSION=n9.0.2
source openur/platforms/common.sh
jobs=${FFPROBE_BUILD_JOBS:-4}

meson setup dav1d/build dav1d "${DAV1D_MESON_ARGS[@]}"
meson compile -C dav1d/build -j "$jobs"
meson install -C dav1d/build

cd ffmpeg
patch -p1 < ../openur/patches/v8.0_dts_es_audio.patch
patch -p1 < ../openur/patches/v8.0_x2645_codec_tag.patch
./configure "${FFMPEG_CONFIGURE_ARGS[@]}" \
    --extra-version=Openur-Plattarr \
    --enable-bsf=extract_extradata \
    --pkg-config-flags=--static \
    --extra-ldexeflags=-static \
    --extra-libs='-lpthread -lm' \
    --target-os=linux
make -j "$jobs" ffprobe
install -m 0755 ffprobe /out/ffprobe
