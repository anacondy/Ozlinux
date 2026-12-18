# OzLinux

**Temple Run: Oz running natively on Linux**: no emulator, no Android container.

<img width="720" height="405" alt="gameplay" src="https://github.com/user-attachments/assets/c8ac6194-927e-4a2f-8e06-7463f991bcb1" />


The Android game (*Temple Run: Oz* v1.7.0, Unity 5.3.5f1 / Mono) is rehosted on Unity's own 5.3.5f1 **Linux**
player. Its data is converted at build time (platform headers, GLES2 → GLCore shader tags, class libraries) and
its C# assemblies are patched (Android/JNI calls contained, offline networking, persistent saves, keyboard controls).

> This repository contains **only the porting tools and documentation**. It contains no game files, no
> decompiled game code and no Unity binaries. You need your own copy of the APK; Unity's 5.3.5f1 Linux player
> is downloaded from Unity's CDN by `setup.sh`.

## Status

| | |
|---|---|
| Gameplay | fully playable, 60 FPS in runs (Intel UHD, Mesa, i3-1115G4) |
| Saves | progress, settings and tutorial state persist across launches |
| Stability | no crashes or thread growth in monitored sessions; freeze catcher built in |
| Resources | ~200 MB private RAM, ~90 MB GPU memory, ~30 % of one CPU core |
| Desktop | app-menu entry with the original icon, proper taskbar icon/title, relocatable package |
| Online features | servers, ads, purchases and leaderboards are gone; requests are answered offline |

## Controls

| Turn | Jump | Slide | Tilt | Pause | Save Me | Mute | Power |
|---|---|---|---|---|---|---|---|
| ← / → | W / ↑ | S / ↓ | hold A / D | Space / P | Enter | M | F |

Mouse/touchpad swipes and the on-screen buttons keep working. F8 flips the menu scroll direction.

## Quick start

```bash
git clone git@github.com:anacondy/Ozlinux.git OzLinux && cd OzLinux
unzip /path/to/temple-run-oz.apk -d unpacked
cd linux_port
tools/setup.sh && tools/build_managed.sh && tools/assemble.sh
build/install.sh          # adds "Temple Run: Oz" to the app menu
```

Build requirements and all options: [`linux_port/README.md`](linux_port/README.md).

## Repository layout

```
README.md                     this page
docs/TECHNICAL_NOTES.md       how the port works; root causes of every blocker (shaders, JNI, crash, saves, input)
linux_port/README.md          build and usage guide
linux_port/tools/             all tools (index: linux_port/tools/README.md)
  ├─ setup.sh, build_managed.sh, assemble.sh, package.sh      entry points
  ├─ retarget.py, convert_shaders.py, make_icons.py            data pipeline
  ├─ TRPatcher/, LinuxShim/                                     managed-code patcher and runtime shim (C#)
  ├─ TempleRunOz.sh, trwindow/, install-desktop.sh             launcher and desktop integration
  └─ monitor.py, report.py, symmap.py                          health monitoring and crash/freeze analysis
```

Generated or third-party content (`unpacked/`, `linux_port/vendor/`, `ref/`, `out/`, `build*/`, `dist/`) is
ignored by git.

## License and legal

The tools and documentation in this repository are released under the [MIT License](LICENSE).

The license covers only this repository's own code. It grants no rights to *Temple Run: Oz*
(© Disney / Imangi Studios) or to Unity (© Unity Technologies). This is an unofficial, non-commercial
interoperability project, not affiliated with or endorsed by them, and it distributes none of their files.
Use it only with a copy of the game you own, and don't share builds or packages made with these tools.
