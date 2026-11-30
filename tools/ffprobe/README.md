# Container media probe

The container rebuilds the sources used by `Openur.FFprobeStatic 9.0.2.508`
with `extract_extradata` enabled. Without this filter, FFmpeg identifies VC-1
headers inside MPEG transport streams but cannot initialize the VC-1 decoder,
so ffprobe exits before producing complete JSON. Increasing the probe size does
not fix a missing filter.

`build.sh` verifies all source archive checksums and retains Openur's configure
options, media-detection patches, and static dav1d decoder. The replacement is
limited to the container's probe; the application package reference is unchanged.
Build tools and source archives remain in the build stage.

`smoke.py` constructs a synthetic 160x120 VC-1 M2TS stream with in-band sequence
and entry-point headers. It checks successful JSON output, decoder initialization,
and extracted headers. It fails against the original bundled probe and runs both
during the probe build and against the completed amd64 and arm64 images as an
unprivileged user. Its skipped pictures test metadata inspection, not playback.

```sh
python3 tools/ffprobe/smoke.py --ffprobe /path/to/ffprobe
python3 tools/ffprobe/smoke.py --image plattarr:local
```

When updating FFmpeg, update the pinned source archives/checksums together with
the package reference and review the corresponding Openur patches and dav1d
version. Remove the container rebuild when the upstream package includes this
filter and passes the same completed-image test.

Sources: [Openur build configuration](https://github.com/Openur/ffprobe-static-build/tree/0e8056a9bbeabedee51c5a1bcf517c755278c68c),
[FFmpeg 9.0.2](https://github.com/FFmpeg/FFmpeg/tree/n9.0.2),
[FFmpeg header extraction](https://ffmpeg.org/ffmpeg-bitstream-filters.html#extract_005fextradata),
[dav1d releases](https://download.videolan.org/videolan/dav1d/).
