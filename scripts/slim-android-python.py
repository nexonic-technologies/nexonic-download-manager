#!/usr/bin/env python3
"""Leaves out of the video engine's Python (libpython.zip.so, from youtubedl-android) what no program on a phone can use:
libraries for compiling other programs (.a), C headers, manuals, Python's own tests and its Python 2 converter.
Every other file is copied as it is, with its attributes (the archive holds symbolic links).

  slim-android-python.py FILE [FILE…]     rewrites each file in place
"""
import os
import re
import sys
import zipfile

UNUSED = re.compile(
    r"\.a$|^usr/include/|^usr/share/(?:man|doc|info)/"
    r"|^usr/lib/python3\.\d+/(?:test|idlelib|turtledemo|lib2to3|ensurepip)/"
    r"|^usr/lib/python3\.\d+/lib-dynload/(?:_test\w*|_ctypes_test|_xxtestfuzz|xxlimited\w*|xxsubtype)\.[^/]*so$")


def slim(path):
    temp = path + ".tmp"
    left_out = 0
    with zipfile.ZipFile(path) as source, zipfile.ZipFile(temp, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as target:
        target.comment = source.comment
        for item in source.infolist():
            if UNUSED.search(item.filename):
                left_out += item.compress_size
                continue
            target.writestr(item, source.read(item), item.compress_type, 9)
    os.replace(temp, path)
    print(f"{path}: {left_out / 1048576:.1f} MB left out")


if __name__ == "__main__":
    for name in sys.argv[1:]:
        slim(name)
