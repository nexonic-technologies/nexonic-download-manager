#!/usr/bin/env python3
"""Checks that an FFmpeg program keeps the picture when it resizes a video: colour bars are made smaller as video frames
(YUV, as every video is) and must come out as the same bars. Up to 0.44 the Windows and Linux programs were built with half
of the Intel code switched off, and every resized video came out as stripes.

  check-ffmpeg-picture.py FFMPEG_PROGRAM
"""
import os
import struct
import subprocess
import sys
import tempfile

BARS = [(230, 20, 20), (20, 200, 20), (20, 20, 230), (235, 235, 235), (30, 30, 30)]


def write_bmp(path, width, height):
    row = b"".join(bytes(reversed(BARS[x * len(BARS) // width])) for x in range(width))
    row += bytes(-len(row) % 4)
    data = row * height
    with open(path, "wb") as f:
        f.write(b"BM" + struct.pack("<IHHI", 54 + len(data), 0, 0, 54))
        f.write(struct.pack("<IiiHHIIiiII", 40, width, height, 1, 24, 0, len(data), 0, 0, 0, 0) + data)


def read_bmp(path):
    with open(path, "rb") as f:
        b = f.read()
    start, = struct.unpack_from("<I", b, 10)
    width, height, _, bits = struct.unpack_from("<iiHH", b, 18)
    step, line = bits // 8, (width * bits // 8 + 3) // 4 * 4
    return width, abs(height), lambda x, y: tuple(b[start + y * line + x * step + c] for c in (2, 1, 0))


def main():
    program = os.path.abspath(sys.argv[1])
    with tempfile.TemporaryDirectory() as folder:
        source, small = os.path.join(folder, "bars.bmp"), os.path.join(folder, "small.bmp")
        write_bmp(source, 1280, 720)
        for size, flags in (((640, 360), ""), ((854, 480), ":flags=lanczos"), ((1920, 1080), ":flags=bicubic")):
            subprocess.run([program, "-hide_banner", "-loglevel", "error", "-y", "-i", source, "-vf",
                            f"format=yuv420p,scale={size[0]}:{size[1]}{flags},format=yuv420p", "-frames:v", "1", small], check=True)
            width, height, pixel = read_bmp(small)
            assert (width, height) == size, f"wrong size: {width}x{height}"
            for i, want in enumerate(BARS):
                for y in (height // 7, height // 2, height * 6 // 7):
                    got = pixel((2 * i + 1) * width // (2 * len(BARS)), y)
                    if max(abs(a - b) for a, b in zip(got, want)) > 14:
                        sys.exit(f"{program}: the resized picture ({width}x{height}) is wrong: {got} instead of {want}")
    print("Resized pictures are right:", program)


if __name__ == "__main__":
    main()
