#!/usr/bin/env python3
"""Map addresses in the stripped release LinuxPlayer to symbols via the development LinuxPlayer.

For each address, take a byte window around it in the release binary, find the same bytes in the
development binary's executable segment, and symbolize the match with gdb.
Usage: symmap.py <release> <dev> <addr>...
"""
import re
import subprocess
import sys


def load_segments(path):
    out = subprocess.run(["readelf", "-lW", path], capture_output=True, text=True).stdout
    segs = []
    for m in re.finditer(r"LOAD\s+(0x[0-9a-f]+)\s+(0x[0-9a-f]+)\s+0x[0-9a-f]+\s+(0x[0-9a-f]+)\s+0x[0-9a-f]+\s+([RWE ]+?)\s+0x[0-9a-f]+\s*$", out, re.M):
        off, vaddr, filesz, flags = int(m[1], 16), int(m[2], 16), int(m[3], 16), m[4]
        segs.append((vaddr, off, filesz, flags))
    return segs


def read_va(data, segs, va, n):
    for vaddr, off, size, _ in segs:
        if vaddr <= va < vaddr + size:
            o = off + va - vaddr
            return data[o:o + n]
    return None


def main():
    rel, dev = sys.argv[1], sys.argv[2]
    rdata, ddata = open(rel, "rb").read(), open(dev, "rb").read()
    rsegs, dsegs = load_segments(rel), load_segments(dev)
    dvaddr, doff, dsize, _ = next(s for s in dsegs if "E" in s[3])
    dtext = ddata[doff:doff + dsize]
    for a in sys.argv[3:]:
        va = int(a, 16)
        hit = None
        # Return addresses point after a call; use bytes before and after, shrinking until unique.
        for before, after in ((24, 24), (16, 16), (12, 12), (24, 8), (8, 16), (32, 0), (0, 32), (0, 24), (0, 16), (0, 12)):
            pat = read_va(rdata, rsegs, va - before, before + after)
            if not pat:
                break
            first = dtext.find(pat)
            if first >= 0 and dtext.find(pat, first + 1) < 0:
                hit = dvaddr + first + before
                break
        if hit is None:
            print(f"{a}: no unique match")
            continue
        sym = subprocess.run(["gdb", "-batch", "-q", dev, "-ex", f"info symbol {hit:#x}"],
                             capture_output=True, text=True).stdout.strip()
        print(f"{a} -> dev {hit:#x}  {sym}")


if __name__ == "__main__":
    main()
