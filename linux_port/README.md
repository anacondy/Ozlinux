# linux_port — build and usage guide

Everything needed to turn the extracted APK into a native Linux build of *Temple Run: Oz*.
For the why, see [`../docs/TECHNICAL_NOTES.md`](../docs/TECHNICAL_NOTES.md); for a per-file index, see
[`tools/README.md`](tools/README.md).

## Requirements

- x86_64 Linux with OpenGL 3.2+ core profile (tested: Arch, KDE Plasma 6 on Wayland/Xwayland, Mesa, Intel UHD)
- To build: `curl`, `bsdtar` (libarchive), `python3`, .NET 10 SDK (`dotnet`), `gcc`, libX11 headers, `zstd`
- To use the freeze catcher: `gdb`
- Your own copy of the *Temple Run: Oz* v1.7.0 APK (original or modified), extracted to `../unpacked`

## Build

```bash
unzip temple-run-oz.apk -d ../unpacked     # once
tools/setup.sh                             # Unity 5.3.5f1 player + class libs (Unity CDN), ref/, Python venv
tools/build_managed.sh                     # LinuxShim + TRPatcher -> out/managed, out/patch_report.txt
tools/assemble.sh                          # -> build/   (release player)
OUT=$PWD/build-dev VARIANT=linux64_withgfx_development_mono tools/assemble.sh   # optional: symbolized dev player
build/install.sh                           # app-menu entry + icon
tools/package.sh                           # optional: dist/TempleRunOz-Linux-x86_64-<date>.tar.zst
```

`setup.sh` downloads about 1.3 GB once (the Linux support `.pkg` and the editor `.deb`). Only the extracted parts are
used afterwards, so the downloads can be deleted.

## Run

Start **Temple Run: Oz** from the app menu, or:

```bash
build/TempleRunOz.sh                       # plain
TR_DEBUG=1 TR_MONITOR=1 build/TempleRunOz.sh   # with health log + freeze catcher (what the menu entry does)
TR_WIDTH=720 TR_HEIGHT=1280 build/TempleRunOz.sh   # bigger window
```

Do not pass Unity's `-screen-width/-screen-height/-screen-fullscreen`: on this player they make it overwrite the
saved prefs (see technical notes §6). Only one instance runs at a time.

## Controls

| Action | Keys | Mouse / touchpad |
|---|---|---|
| Turn left / right | Left / Right arrows | swipe left / right |
| Jump | W / Up | swipe up |
| Slide | S / Down | swipe down |
| Tilt left / right | A / D (hold) | — |
| Pause / resume | Space or P | pause button |
| Save Me (continue) | Enter, only while the prompt is shown | gem button |
| Mute / unmute | M (remembered) | — |
| Use power | F | double-click |
| Menu scroll direction | F8 (remembered) | — |
| Back | Escape | UI buttons |

Gameplay keys are ignored during the intro fly-in, as in the original game.

## Environment switches

| Variable | Effect |
|---|---|
| `TR_DEBUG=1` | trace keys, actions and prefs writes into the perf log; allow the freeze catcher to attach |
| `TR_MONITOR=1` | start `tools/monitor.py --once` for this session (`build/logs/monitor-*.csv`) |
| `TR_FPS=30` / `TR_FPS=vsync` | frame-rate cap / follow the display refresh (default: the game's own 60 + vsync) |
| `TR_WIDTH` / `TR_HEIGHT` | window size, written to prefs by the launcher |
| `TR_INVERT_SCROLL=0/1` | force the menu scroll direction |
| `TR_ONLINE=1` | let the game make real http(s) requests (its servers are gone; this brings back the curl/OpenSSL crash) |
| `TR_PERF=0` | disable the in-game perf log |
| `TR_LOG=path` | Player.log location |

## Files at runtime

| What | Where |
|---|---|
| Saves, settings, `Player.log`, `linuxport_perf.log` | `~/.config/unity3d/Disney/TempleRunOz/` |
| Session health logs, freeze captures | `build/logs/monitor-*.csv`, `build/logs/freeze-*.txt` |
| Session summary | `python3 build/tools/report.py` |
| Menu entry | `~/.local/share/applications/templerunoz.desktop` (`build/install.sh --uninstall` removes it) |

## Known limitations

- Online features (servers, ads, purchases, Facebook, leaderboards) are gone and answered offline.
- The release player shows Unity's splash screen; `ScreenSelector.so` logs a missing `libgtk-x11-2.0` (harmless).
- Short hitches on some screen transitions; one unexplained freeze report is still being tracked (technical notes §10).
