#!/usr/bin/env python3
"""Summarize a play session: in-game perf log + external monitor CSV + Player.log anomalies.

Usage: report.py [monitor.csv]   (defaults to the newest logs/monitor-*.csv)
"""
import collections
import csv
import glob
import os
import statistics
import sys
from pathlib import Path

PORT = Path(__file__).resolve().parent.parent
DATA = Path.home() / ".config/unity3d/Disney/TempleRunOz"


def pct(values, p):
    if not values:
        return float("nan")
    s = sorted(values)
    return s[min(len(s) - 1, int(p / 100 * len(s)))]


def perf_section():
    path = DATA / "linuxport_perf.log"
    rows, events = [], []
    for line in path.read_text().splitlines():
        if line.startswith("#"):
            continue
        parts = line.split()
        if len(parts) > 1 and parts[1] == "EVENT":
            events.append((float(parts[0]), " ".join(parts[2:])))
        elif len(parts) >= 11:
            rows.append(dict(t=float(parts[0]), fps=float(parts[1]), worst=float(parts[2]), f20=int(parts[3]),
                             f33=int(parts[4]), f50=int(parts[5]), f100=int(parts[6]), mono=float(parts[7]),
                             gcs=int(parts[8]), threads=int(parts[9]), scene=parts[10]))
    print(f"== In-game perf ({path}), {len(rows)} windows of 2 s, session {rows[-1]['t'] if rows else 0:.0f} s")
    by_scene = collections.defaultdict(list)
    for r in rows:
        by_scene[r["scene"]].append(r)
    for scene, rs in by_scene.items():
        fps = [r["fps"] for r in rs]
        print(f"  {scene:9s} {len(rs) * 2:5d}s  fps avg {statistics.mean(fps):5.1f}  p5 {pct(fps, 5):5.1f}  min {min(fps):5.1f}"
              f" | frames >33ms {sum(r['f33'] for r in rs):4d}  >50ms {sum(r['f50'] for r in rs):4d}"
              f"  >100ms {sum(r['f100'] for r in rs):3d}  worst {max(r['worst'] for r in rs):7.1f} ms")
    if rows:
        print(f"  mono heap {rows[0]['mono']:.1f} -> {rows[-1]['mono']:.1f} MB (max {max(r['mono'] for r in rows):.1f}),"
              f" GCs {sum(r['gcs'] for r in rows)}, threads {min(r['threads'] for r in rows)}..{max(r['threads'] for r in rows)}")
        hitches = sorted(rows, key=lambda r: -r["worst"])[:8]
        print("  worst windows: " + ", ".join(f"t={r['t']:.0f}s {r['worst']:.0f}ms ({r['scene']}, gc={r['gcs']})" for r in hitches))
    keys = collections.Counter(e for _, e in events if e.startswith(("key ", "action ", "scroll")))
    print(f"  input events: {sum(keys.values())}  " + ", ".join(f"{k} x{v}" for k, v in keys.most_common(25)))
    other = [f"{t:.0f}s {e}" for t, e in events if not e.startswith(("key ", "action ", "scroll", "net-blocked", "prefs set"))]
    if other:
        print("  other events: " + "; ".join(other[:20]))
    blocked = collections.Counter(e.split()[1] for _, e in events if e.startswith("net-blocked"))
    if blocked:
        print("  blocked network: " + ", ".join(f"{h} x{n}" for h, n in blocked.most_common()))


def monitor_section(path):
    with open(path) as f:
        rows = list(csv.DictReader(f))
    if not rows:
        return
    num = lambda k: [float(r[k]) for r in rows if r[k] not in ("", "?")]
    print(f"== System monitor ({os.path.basename(path)}), {len(rows)} s")
    for k, label in (("rss_mb", "RSS MB"), ("pss_mb", "PSS MB"), ("uss_mb", "USS MB (private)"),
                     ("swap_mb", "swapped out MB"), ("gpu_mem_mb", "GPU memory MB"), ("threads", "threads"),
                     ("cpu_pct", "CPU % (1 core=100)"),
                     ("gpu_render_pct", "GPU render %"), ("gpu_mhz", "GPU MHz"), ("cpu_mhz", "CPU MHz"),
                     ("cpu_temp_c", "CPU temp C"), ("io_read_mb", "disk read MB (cum)"),
                     ("majflt", "major faults (cum)"), ("sys_avail_mb", "system RAM avail MB"),
                     ("sys_swap_used_mb", "system swap used MB"), ("heartbeat_age_s", "heartbeat age s")):
        if k not in rows[0]:
            continue
        v = num(k)
        if not v:
            continue
        print(f"  {label:20s} start {v[0]:7.0f}  avg {statistics.mean(v):7.0f}  p95 {pct(v, 95):7.0f}  max {max(v):7.0f}  end {v[-1]:7.0f}")
    peak = max(num('hwm_mb')) if 'hwm_mb' in rows[0] else max(num('rss_mb'))
    print(f"  peak RSS {peak:.0f} MB; AC online: {rows[-1]['ac_online']}; battery {rows[0]['battery_pct']}% -> {rows[-1]['battery_pct']}%")


def log_section():
    path = DATA / "Player.log"
    text = path.read_text(errors="replace").splitlines()
    interesting = collections.Counter()
    for line in text:
        if any(s in line for s in ("Exception", "Error", "error", "Crash", "Assertion", "out of memory")) \
                and "[LinuxPort] suppressed" not in line and not line.startswith("  at ") and "GL_" not in line:
            interesting[line.strip()[:160]] += 1
    print(f"== Player.log anomalies ({len(text)} lines)")
    for line, n in interesting.most_common(15):
        print(f"  x{n:<4d} {line}")


def main():
    perf_section()
    mons = sorted(glob.glob(str(PORT / "logs" / "monitor-*.csv")))
    path = sys.argv[1] if len(sys.argv) > 1 else (mons[-1] if mons else None)
    if path:
        monitor_section(path)
    log_section()


if __name__ == "__main__":
    main()
