#!/usr/bin/env python3
"""Inspect a wholly synthetic VC-1 M2TS stream with in-band decoder headers.

The fixture uses 160x120 Advanced Profile headers and skipped pictures. It tests
metadata extraction and decoder initialization, not picture reconstruction. No
sample bytes or metadata come from a real media file.
"""

import argparse
import json
from pathlib import Path
import subprocess
import tempfile


def bits(*fields):
    value = "".join(format(value, f"0{width}b") for value, width in fields)
    value += "0" * (-len(value) % 8)
    return int(value, 2).to_bytes(len(value) // 8, "big")


def escape(data):
    result = bytearray()
    for value in data:
        if result[-2:] == b"\x00\x00" and value <= 3:
            result.append(3)
        result.append(value)
    return bytes(result)


def section(table, body):
    data = bytes([table]) + (0xb000 | (len(body) + 4)).to_bytes(2, "big") + body
    crc = 0xffffffff
    for value in data:
        crc ^= value << 24
        for _ in range(8):
            crc = ((crc << 1) ^ (0x04c11db7 if crc & 0x80000000 else 0)) & 0xffffffff
    return b"\x00" + data + crc.to_bytes(4, "big")


def packet(pid, data, counter):
    # A single payload packet, padded with an adaptation field to 188 bytes.
    assert len(data) <= 183
    header = bytes([0x47, 0x40 | (pid >> 8), pid & 255, 0x30 | (counter & 15)])
    padding = 183 - len(data)
    adaptation = b"\x00" + b"\xff" * (padding - 1) if padding else b""
    return header + bytes([padding]) + adaptation + data


def pts(value):
    return bytes([0x21 | ((value >> 29) & 14), (value >> 22) & 255,
                  1 | ((value >> 14) & 254), (value >> 7) & 255, 1 | ((value << 1) & 254)])


def fixture():
    sequence = bits(
        (3, 2), (0, 3), (1, 2),  # Advanced profile, level 0, 4:2:0 chroma
        (0, 3), (0, 5), (0, 1),  # Post-processing hints
        (79, 12), (59, 12),       # Coded width/height: (value + 1) * 2
        (0, 4), (1, 1), (0, 1),  # Progressive flags, reserved bit, no PsF
        (1, 1), (159, 14), (119, 14),  # Display dimensions
        (1, 1), (1, 4),          # Square pixels
        (1, 1), (1, 1), (799, 16),  # Frame rate: (799 + 1) / 32 = 25
        (0, 1), (0, 1),          # No color description or HRD parameters
    )
    entry = bits((0, 1), (1, 1), (0, 3), (1, 1), (0, 10))
    payload = (b"\x00\x00\x01\x0f" + escape(sequence)
               + b"\x00\x00\x01\x0e" + escape(entry)
               + b"\x00\x00\x01\x0d\xf0")  # Skipped picture
    pat = section(0, b"\x00\x01\xc1\x00\x00\x00\x01\xe1\x00")
    pmt = section(2, b"\x00\x01\xc1\x00\x00\xf0\x11\xf0\x06"
                  b"\x05\x04HDMV\xea\xf0\x11\xf0\x00")
    result = bytearray()
    for index in range(25):
        pes = (b"\x00\x00\x01\xfd" + (len(payload) + 8).to_bytes(2, "big")
               + b"\x80\x80\x05" + pts(90000 + index * 3600) + payload)
        for pid, data in [(0, pat), (0x100, pmt), (0x1011, pes)]:
            result += b"\x00\x00\x00\x00" + packet(pid, data, index)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument("--ffprobe", type=Path)
    target.add_argument("--image", help="Test the completed Docker image as an unprivileged user")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="plattarr-media-probe-") as directory:
        root = Path(directory)
        root.chmod(0o755)
        sample = root / "synthetic-vc1.m2ts"
        sample.write_bytes(fixture())
        sample.chmod(0o644)
        command = [str(args.ffprobe.resolve())] if args.ffprobe else [
            "docker", "run", "--rm", "--network", "none", "--read-only",
            "--user", "65534:65534", "--volume", f"{root}:/media-probe:ro",
            "--entrypoint", "/app/bin/ffprobe", args.image,
        ]
        path = str(sample) if args.ffprobe else "/media-probe/synthetic-vc1.m2ts"
        result = subprocess.run(command + [
            "-v", "error", "-probesize", "50000000", "-show_streams",
            "-show_format", "-of", "json", path,
        ], capture_output=True, text=True, timeout=60)
        assert result.returncode == 0, f"ffprobe failed ({result.returncode}): {result.stderr}"
        data = json.loads(result.stdout)
        assert len(data["streams"]) == 1, data
        video = data["streams"][0]
        expected = {"codec_name": "vc1", "profile": "Advanced", "width": 160,
                    "height": 120, "pix_fmt": "yuv420p", "extradata_size": 23}
        assert all(video.get(key) == value for key, value in expected.items()), video
        assert data["format"]["format_name"] == "mpegts", data
        print("PASS: VC-1 transport-stream headers and video metadata inspected")


if __name__ == "__main__":
    main()
