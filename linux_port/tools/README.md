# tools

| File | Purpose |
|---|---|
| **Entry points** | |
| `setup.sh` | one-time: download/extract Unity 5.3.5f1 Linux player + .NET 2.0 class libs, fill `ref/`, Python venv |
| `build_managed.sh` | build `LinuxShim` and `TRPatcher`, write patched game assemblies to `out/managed/` |
| `assemble.sh` | produce a runnable player tree (`build/` by default; `OUT`, `VARIANT` override) |
| `package.sh` | relocatable release archive in `dist/` + SHA-256 |
| **Data pipeline** (called by `assemble.sh`) | |
| `retarget.py` | rewrite serialized-file BuildTarget 13 (Android) → 24 (StandaloneLinux64) |
| `convert_shaders.py` | retag GLES2 shader programs as GLCore (UnityPy + LZ4), with a round-trip check |
| `make_icons.py` | launcher icon sizes + window-icon pixels from the APK resources |
| **Managed code** | |
| `TRPatcher/` | Mono.Cecil patcher: JNI containment, constant replacements, call redirects, input/runtime hooks |
| `LinuxShim/` | runtime support DLL loaded by the game: keyboard, pause, mute, Save Me, offline network, prefs flush, perf log, diagnostics |
| **Runtime / desktop** (copied into the build) | |
| `TempleRunOz.sh` | launcher: prefs seeding, single-instance lock, window helper, optional monitor |
| `trwindow/trwindow.c` | `LD_PRELOAD` helper setting `WM_CLASS`, title and icon on the player window |
| `install-desktop.sh` | install/uninstall the app-menu entry and icons (`install.sh` in the build) |
| `README-PLAY.txt` | player-facing readme shipped in the package |
| **Diagnostics** | |
| `monitor.py` | per-second resource log + freeze catcher (gdb, Mono method names, engine symbols) |
| `report.py` | summary of a session: frame pacing, hitches, memory, threads, inputs, log anomalies |
| `symmap.py` | map addresses in the stripped release player to symbols via the development player |
| **Development helpers** | |
| `run.sh`, `session.sh` | timed test runs; scripted sessions with screenshots and synthetic input |
| `requirements.txt` | Python dependencies for the data pipeline |
