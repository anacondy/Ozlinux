#!/usr/bin/env python3
"""Retag Unity 5.3 GLES2 shader subprograms as GLCore so the Linux player (-force-glcore) uses them.

The 5.3 Linux player still contains the unified GLES backend (GlslGpuProgramGLES, _gles* attribute
bindings), and Mesa accepts '#version 100' GLSL in a core-profile context, so the program source is
kept unchanged; only the platform tag in m_Script and the program type in the subprogram blob change.

Usage: convert_shaders.py <Data dir>        (modifies files in place: run on the build copy only)
"""
import struct
import sys
from pathlib import Path

import lz4.block
import UnityPy

GLES2 = 5      # ShaderGpuProgramType kShaderGpuProgramGLES
GLCORE32 = 6   # kShaderGpuProgramGLCore32
SKIP = {"unity default resources"}  # Linux player's own, already has glcore programs


def retag_blob(blob: bytes, size: int) -> tuple[bytes, int, int]:
    raw = bytearray(lz4.block.decompress(blob, uncompressed_size=size))
    count = struct.unpack_from("<i", raw, 0)[0]
    changed = 0
    for i in range(count):
        off, length = struct.unpack_from("<ii", raw, 4 + 8 * i)
        if length >= 8 and struct.unpack_from("<i", raw, off + 4)[0] == GLES2:
            struct.pack_into("<i", raw, off + 4, GLCORE32)
            changed += 1
    return lz4.block.compress(bytes(raw), mode="high_compression", store_size=False), len(raw), changed


def convert_file(path: Path) -> tuple[int, int]:
    env = UnityPy.load(str(path))
    sf = env.file
    before = {o.path_id: o.get_raw_data() for o in sf.objects.values() if o.type.name != "Shader"}
    shaders = programs = 0
    for obj in list(sf.objects.values()):
        if obj.type.name != "Shader":
            continue
        tree = obj.read_typetree()
        script = tree["m_Script"]
        if 'SubProgram "gles "' not in script:
            continue
        blob, size, n = retag_blob(bytes(tree["m_SubProgramBlob"]), tree["decompressedSize"])
        tree["m_Script"] = script.replace('SubProgram "gles "', 'SubProgram "glcore "')
        tree["m_SubProgramBlob"] = list(blob)
        tree["decompressedSize"] = size
        obj.save_typetree(tree)
        shaders += 1
        programs += n
    if not shaders:
        return 0, 0
    data = sf.save()
    # Round-trip check: every non-shader object must be byte-identical.
    check = UnityPy.load(data).file
    for o in check.objects.values():
        if o.path_id in before and o.get_raw_data() != before[o.path_id]:
            raise RuntimeError(f"{path.name}: object {o.path_id} ({o.type.name}) changed on save")
    for o in check.objects.values():
        if o.type.name == "Shader":
            o.read_typetree()  # must parse back cleanly
    path.write_bytes(data)
    return shaders, programs


def main() -> None:
    data_dir = Path(sys.argv[1])
    total_s = total_p = 0
    for p in sorted(data_dir.rglob("*")):
        if not p.is_file() or p.name in SKIP or p.suffix in (".dll", ".so", ".resource") or "Mono" in p.parts:
            continue
        if b'SubProgram "gles "' not in p.read_bytes():
            continue
        s, n = convert_file(p)
        print(f"{p.relative_to(data_dir)}: {s} shaders, {n} programs")
        total_s += s
        total_p += n
    print(f"converted {total_s} shaders / {total_p} GLES2 programs -> GLCore")


if __name__ == "__main__":
    main()
