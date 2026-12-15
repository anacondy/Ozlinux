#!/usr/bin/env python3
"""Rewrite the BuildTarget field in Unity 5.x serialized file headers (in place).

Header (format version 9..21): metadataSize, fileSize, version, dataOffset (big-endian u32),
endianness u8 + 3 reserved, then metadata: unityVersion C-string, targetPlatform i32.
"""
import struct
import sys
from pathlib import Path

ANDROID = 13
LINUX64 = 24


def retarget(path: Path, target: int) -> str | None:
    with open(path, "r+b") as f:
        head = f.read(64)
        if len(head) < 40:
            return None
        _, _, version, _ = struct.unpack(">IIII", head[:16])
        if not 9 <= version <= 21:
            return None
        big_endian = head[16] != 0
        end = head.find(b"\0", 20)
        if end < 0 or not head[20:end].startswith(b"5."):
            return None
        fmt = ">i" if big_endian else "<i"
        old = struct.unpack_from(fmt, head, end + 1)[0]
        if old == target:
            return f"{path.name}: already {target}"
        if old != ANDROID:
            return f"{path.name}: unexpected target {old}, skipped"
        f.seek(end + 1)
        f.write(struct.pack(fmt, target))
        return ""


def main() -> None:
    data = Path(sys.argv[1])
    target = int(sys.argv[2]) if len(sys.argv) > 2 else LINUX64
    done = 0
    for p in sorted(data.rglob("*")):
        if not p.is_file() or p.suffix in (".dll", ".so", ".resource") or "Mono" in p.parts:
            continue
        msg = retarget(p, target)
        if msg == "":
            done += 1
        elif msg:
            print(msg)
    print(f"retargeted {done} files")


if __name__ == "__main__":
    main()
