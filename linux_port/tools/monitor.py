#!/usr/bin/env python3
"""External health monitor + freeze catcher for the Temple Run: Oz Linux port.

Waits for TempleRunOz.x86_64, samples it every second until it exits, writes logs/monitor-<time>.csv and
prints a live line every 5 s.

Freeze catcher: the game writes linuxport_perf.log from its main thread every 2 s. If that heartbeat stops for
FREEZE_SECONDS while the process is alive, the monitor captures per-thread CPU/state, a gdb backtrace of every
thread (needs the game started with TR_DEBUG=1 so it allows ptrace attach), managed (C#) method names for the
main thread via Mono, and dev-player symbols for engine frames -> logs/freeze-<time>.txt.
"""
import glob
import os
import re
import subprocess
import sys
import time
from pathlib import Path

PORT = Path(__file__).resolve().parent.parent
PERF = Path.home() / ".config/unity3d/Disney/TempleRunOz/linuxport_perf.log"
# Symbolized dev player (optional): next to the tools in the source tree, or a sibling of a build dir.
DEV_PLAYER = next((p for p in (PORT / "build-dev" / "TempleRunOz.x86_64",
                               PORT.parent / "build-dev" / "TempleRunOz.x86_64") if p.exists()),
                  PORT / "build-dev" / "TempleRunOz.x86_64")
TICK = os.sysconf("SC_CLK_TCK")
FREEZE_SECONDS = 8

COLUMNS = ("t,rss_mb,pss_mb,uss_mb,swap_mb,gpu_mem_mb,threads,cpu_pct,gpu_render_pct,gpu_mhz,cpu_mhz,cpu_temp_c,"
           "io_read_mb,io_write_mb,majflt,vol_ctxsw,invol_ctxsw,sys_avail_mb,sys_swap_used_mb,load1,"
           "heartbeat_age_s,ac_online,battery_pct")


def find_pid():
    for p in glob.glob("/proc/[0-9]*/exe"):
        try:
            if os.readlink(p).endswith("/TempleRunOz.x86_64"):
                return int(p.split("/")[2])
        except OSError:
            pass
    return None


def read(path, default=None):
    try:
        with open(path) as f:
            return f.read().strip()
    except OSError:
        return default


def kv(path):
    out = {}
    for line in (read(path, "") or "").splitlines():
        k, _, v = line.partition(":")
        out[k.strip()] = v.strip()
    return out


def kb(d, key):
    return int(d.get(key, "0 kB").split()[0]) if d.get(key) else 0


def stat_fields(path):
    return (read(path, "") or "").rsplit(")", 1)[-1].split()


def cpu_ticks(pid):
    f = stat_fields(f"/proc/{pid}/stat")
    return int(f[11]) + int(f[12]) if len(f) > 12 else 0


def drm_info(pid):
    """(render engine busy ns, resident GPU memory KiB) summed over unique DRM clients."""
    clients = {}
    for fi in glob.glob(f"/proc/{pid}/fdinfo/*"):
        txt = read(fi, "") or ""
        if "drm-client-id" not in txt:
            continue
        d = kv(fi)
        cid = d.get("drm-client-id")
        busy = int(d.get("drm-engine-render", "0 ns").split()[0])
        mem = sum(int(v.split()[0]) for k, v in d.items() if k.startswith("drm-resident-") and v.endswith("KiB"))
        mem += sum(int(v.split()[0]) * 1024 for k, v in d.items() if k.startswith("drm-resident-") and v.endswith("MiB"))
        clients[cid] = (busy, mem)
    return sum(b for b, _ in clients.values()), sum(m for _, m in clients.values())


def hwmon(name):
    for h in glob.glob("/sys/class/hwmon/hwmon*"):
        if read(f"{h}/name") == name:
            return h
    return None


def run(cmd, timeout):
    try:
        return subprocess.run(cmd, capture_output=True, text=True, timeout=timeout).stdout
    except subprocess.TimeoutExpired as e:
        return (e.stdout or b"").decode(errors="replace") if isinstance(e.stdout, bytes) else (e.stdout or "") + "\n<gdb timed out>\n"


def capture_freeze(pid, stamp, age):
    out_path = PORT / "logs" / f"freeze-{stamp}.txt"
    lines = [f"# freeze capture: pid {pid}, heartbeat age {age:.1f}s, {time.ctime()}"]

    # Per-thread state and CPU over one second: a spinning thread (infinite loop) vs. all sleeping (deadlock).
    def threads():
        res = {}
        for t in glob.glob(f"/proc/{pid}/task/*"):
            f = stat_fields(f"{t}/stat")
            if len(f) > 12:
                res[int(t.rsplit("/", 1)[1])] = (read(f"{t}/comm", "?"), f[0], int(f[11]) + int(f[12]),
                                                read(f"{t}/wchan", "?"))
        return res
    a = threads()
    time.sleep(1)
    b = threads()
    lines.append("\n## threads (tid comm state cpu%-over-1s wchan)")
    for tid in sorted(b):
        comm, state, ticks, wchan = b[tid]
        cpu = (ticks - a.get(tid, (0, 0, ticks))[2]) / TICK * 100
        lines.append(f"{tid:8d} {comm:16s} {state} {cpu:5.0f}% {wchan}")

    bt = run(["gdb", "-batch", "-nx", "-p", str(pid), "-ex", "set pagination off",
              "-ex", "info threads", "-ex", "thread apply all bt 40"], 90)
    lines.append("\n## gdb: all threads")
    lines.append(bt)

    # Managed frames on the main thread (tid == pid is thread 1 in gdb): ask Mono for the method names.
    main = bt.split("Thread 1 ", 1)[-1].split("\nThread ", 1)[0] if "Thread 1 " in bt else ""
    addrs = re.findall(r"#\d+\s+(0x[0-9a-f]+) in \?\? \(\)\s*$", main, re.M)
    # Mono JIT code lives in anonymous executable mappings; only those addresses are safe to hand to Mono.
    jit = []
    for line in (read(f"/proc/{pid}/maps", "") or "").splitlines():
        f = line.split()
        if len(f) == 5 and "x" in f[1]:
            lo, hi = (int(x, 16) for x in f[0].split("-"))
            jit.append((lo, hi))
    exe_lo, exe_hi = 0x400000, 0x4000000
    managed = [a for a in addrs if any(lo <= int(a, 16) < hi for lo, hi in jit)]
    native = [a for a in addrs if exe_lo <= int(a, 16) < exe_hi]
    if managed:
        expr = ("print ((char*(*)(void*,int))mono_method_full_name)(*(void**)((void*(*)(void*,void*))"
                "mono_jit_info_table_find)(((void*(*)(void))mono_domain_get)(), (void*){}), 1)")
        # unwindonsignal: if a call faults, gdb rolls the frame back instead of leaving the game to die.
        cmd = ["gdb", "-batch", "-nx", "-p", str(pid), "-ex", "set unwindonsignal on",
               "-ex", "set unwind-on-terminating-exception on", "-ex", "thread 1"]
        for a in managed[:20]:
            cmd += ["-ex", f"echo {a} => \\n", "-ex", expr.format(a)]
        lines.append("\n## main thread: managed frames (Mono)")
        lines.append(run(cmd, 60))
    if native and DEV_PLAYER.exists():
        exe = os.readlink(f"/proc/{pid}/exe")
        lines.append("\n## main thread: engine frames via dev-player symbols")
        lines.append(run([sys.executable, str(PORT / "tools" / "symmap.py"), exe, str(DEV_PLAYER)] + native[:25], 300))

    out_path.write_text("\n".join(lines))
    return out_path


def main():
    # Keep watching: every game launch gets its own monitor-*.csv. Stop with Ctrl+C.
    # --once: watch a single game session and exit (used by the launcher with TR_MONITOR=1).
    if "--once" in sys.argv:
        watch_once()
        return
    while True:
        watch_once()


def watch_once():
    print("waiting for TempleRunOz.x86_64 ...", flush=True)
    pid = None
    while pid is None:
        pid = find_pid()
        time.sleep(0.5)
    started = time.time()
    stamp = time.strftime("%Y%m%d-%H%M%S")
    out_path = PORT / "logs" / f"monitor-{stamp}.csv"
    out_path.parent.mkdir(exist_ok=True)
    core = hwmon("coretemp")
    cpus = glob.glob("/sys/devices/system/cpu/cpu[0-9]*/cpufreq/scaling_cur_freq")
    print(f"pid {pid} -> {out_path}", flush=True)
    t0 = time.time()
    last_cpu, (last_gpu, _), last_t = cpu_ticks(pid), drm_info(pid), time.time()
    frozen = False
    with open(out_path, "w") as out:
        out.write(COLUMNS + "\n")
        n = 0
        while os.path.exists(f"/proc/{pid}"):
            time.sleep(1)
            st = kv(f"/proc/{pid}/status")
            if not st:
                break
            now = time.time()
            c, (g, gmem) = cpu_ticks(pid), drm_info(pid)
            dt = now - last_t
            cpu = (c - last_cpu) / TICK / dt * 100
            gpu = (g - last_gpu) / 1e9 / dt * 100 if g else -1
            last_cpu, last_gpu, last_t = c, g, now
            roll = kv(f"/proc/{pid}/smaps_rollup")
            rss, pss, swap = kb(st, "VmRSS") / 1024, kb(roll, "Pss") / 1024, kb(roll, "Swap") / 1024
            uss = (kb(roll, "Private_Clean") + kb(roll, "Private_Dirty")) / 1024
            io = kv(f"/proc/{pid}/io")
            rd, wr = int(io.get("read_bytes", 0)) / 1048576, int(io.get("write_bytes", 0)) / 1048576
            f = stat_fields(f"/proc/{pid}/stat")
            majflt = int(f[9]) if len(f) > 9 else 0
            mem = kv("/proc/meminfo")
            avail = kb(mem, "MemAvailable") / 1024
            swap_used = (kb(mem, "SwapTotal") - kb(mem, "SwapFree")) / 1024
            load1 = (read("/proc/loadavg", "0") or "0").split()[0]
            thr = int(st.get("Threads", "0"))
            gmhz = read("/sys/class/drm/card1/gt_act_freq_mhz", "-1")
            cmhz = sum(int(read(p, "0")) for p in cpus) / max(1, len(cpus)) / 1000
            temp = int(read(f"{core}/temp1_input", "0")) / 1000 if core else -1
            ac = read("/sys/class/power_supply/ADP1/online", "?")
            bat = read("/sys/class/power_supply/BAT0/capacity", "?")
            try:
                hb = PERF.stat().st_mtime
                age = now - hb if hb >= started else -1
            except OSError:
                age = -1
            out.write(f"{now - t0:.0f},{rss:.0f},{pss:.0f},{uss:.0f},{swap:.0f},{gmem / 1024:.0f},{thr},{cpu:.0f},{gpu:.0f},"
                      f"{gmhz},{cmhz:.0f},{temp:.0f},{rd:.1f},{wr:.1f},{majflt},{st.get('voluntary_ctxt_switches', 0)},"
                      f"{st.get('nonvoluntary_ctxt_switches', 0)},{avail:.0f},{swap_used:.0f},{load1},{age:.0f},{ac},{bat}\n")
            out.flush()
            if age > FREEZE_SECONDS and not frozen:
                frozen = True
                print(f"!!! main-thread heartbeat stalled for {age:.0f}s (CPU {cpu:.0f}%) - capturing ...", flush=True)
                path = capture_freeze(pid, time.strftime("%Y%m%d-%H%M%S"), age)
                print(f"!!! freeze capture written: {path}", flush=True)
            elif frozen and 0 <= age < 3:
                frozen = False
                print(f"heartbeat resumed at t={now - t0:.0f}s", flush=True)
            n += 1
            if n % 5 == 0:
                print(f"t={now - t0:4.0f}s RSS={rss:4.0f} PSS={pss:4.0f} USS={uss:4.0f} GPUmem={gmem / 1024:4.0f}MB "
                      f"thr={thr:3d} CPU={cpu:3.0f}% GPU={gpu:3.0f}% {temp:.0f}C hb={age:.0f}s avail={avail:.0f}MB "
                      f"ac={ac} bat={bat}%", flush=True)
    print(f"process exited; samples in {out_path}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
