# Technical notes

How *Temple Run: Oz* (Android, v1.7.0) runs natively on Linux, and the root causes of every blocker found
on the way. All addresses/names refer to Unity **5.3.5f1, build `960ebf59018a`**, Mono 2.6.5.

## 1. Starting point

- The APK's native libraries (`libmain.so`, `libunity.so`, `libmono.so`, armeabi-v7a + x86) are a stock
  Unity 5.3.5f1 Android player. There is no game-specific native code: all game logic is managed C#
  (`Assembly-CSharp.dll`, `Assembly-CSharp-firstpass.dll`) running on Unity's Mono.
- `assets/bin/Data/settings.xml` has `useObb=False`: all data ships inside the APK.
- Data: `level0` and `sharedassets0` stored as 1 MB `.splitN` parts (an Android-only storage detail),
  1,354 GUID-named serialized files (Resources), 197 FSB5 `.resource` audio banks.
- Unity's CDN still serves the exact-match **Linux** player for the same build, including an unstripped
  development variant with symbols. That makes rehosting possible instead of emulating Android.

## 2. Rehosting the data

| Blocker | Evidence | Fix |
|---|---|---|
| Split files | `level0.split0`, `.split1`, ... | concatenate back into whole files |
| Platform check | `The file can not be loaded because it was created for another build target ... Build target is: 13` | rewrite the BuildTarget int in each serialized header from 13 (Android) to 24 (StandaloneLinux64), 1,359 files |
| Built-in resources | Android `unity default resources` only has mobile shaders | use the Linux player's own copy |
| Stripped class libraries | `MissingMethodException: BinaryFormatter.set_DefaultSurrogateSelector`; Roslyn cannot even find `CompilationRelaxationsAttribute` | use the full .NET 2.0 profile (`mscorlib`, `System`, `System.Core`, ...) from the 5.3.5f1 editor package |
| Engine assembly | Android `UnityEngine.dll` binds Android internal calls | use the Linux player's `UnityEngine.dll` (same public API, game assemblies bind unchanged) |

Texture formats (ETC1/ETC2/RGBA4444, one PVRTC) and audio (PCM, Vorbis) load as-is with Mesa on Intel.

## 3. Shaders: GLES2-only data on a desktop-GL player

All 99 game shaders contain only `SubProgram "gles "` (GLES2) programs. In 5.3 the program code is stored in an
LZ4-compressed `m_SubProgramBlob`; each entry starts with a version and a `ShaderGpuProgramType`
(5 = GLES, 6 = GLCore32). The Linux player only offers `-force-glcore*` and legacy `-force-opengl`.

Two findings made a no-rewrite conversion possible:

1. The Linux player still contains Unity's *unified* GL backend (`GlslGpuProgramGLES`), including the GLES2
   attribute table (`_glesVertex`, `_glesMultiTexCoord0`, ...) and `#version 100` handling. Only program
   **selection** skips GLES programs on desktop.
2. Mesa compiles and links GLSL ES 1.00 (`#version 100`) shaders in an OpenGL 4.6 **core** context
   (verified with a standalone EGL probe).

So `convert_shaders.py` retags type 5 → 6 in the blob and `"gles "` → `"glcore "` in the shader text
(78 shaders, 595 programs), verifying that every other object in each file stays byte-identical. Result:
0 unsupported-shader warnings (86 before).

## 4. Managed code: Android/JNI and platform glue

The decompiled code keeps the `UNITY_ANDROID` paths, so desktop runs hit `AndroidJavaClass`/`AndroidJNI` calls
that throw (`MissingMethodException` from missing icalls). `TRPatcher` (Mono.Cecil) rewrites the game assemblies:

- **Generic containment:** every method referencing `AndroidJava*`, `AndroidJNI*` or a
  `DllImport("__Internal")` stub (205 methods: Kochava, Tapjoy, HockeyApp, MoPub, BlueKai, Google/Amazon IAP,
  Etcetera, GameCircle, Twitter, SysFont, ...) is wrapped in `try/catch` that logs once and returns `default`.
  Code before the failing call still runs, which matters for methods like `SharingManagerBinding.Awake`.
- **Values the Java activity used to supply:** bundle version `1.7.0` (the game `int.Parse`s it; an empty string
  crashed *Play*), bundle id, locale, display DPI, screen density.
- **Kochava:** its SDK retries a dead endpoint every 30 s and posts every queued event; it is made inert offline.

`SysFont` labels needed no work: in this build `UISysFontLabel` is already an NGUI `UILabel` with bitmap fonts.

## 5. Root cause: crash (SIGABRT) and freezes from dead servers

Symptom: freezes, then `SIGABRT` after a few minutes. The core dump showed **343 threads** blocked in
`TLSAllocator<StackAllocator>::ThreadCleanup()`, and the aborting thread in:

```
SSL_CTX_new → RAND_bytes → ssleay_rand_bytes → … → ERR_set_mark → int_thread_set_item → lh_insert → expand → realloc → abort
```

(addresses mapped from the stripped release player to the symbolized development player by byte matching,
`symmap.py`). Unity 5.3's `WWW` runs each request on its own curl thread with a statically linked OpenSSL
whose per-thread error table is not safe under concurrent `SSL_CTX_new`. The game and its SDKs fire many
HTTPS requests to backends that no longer exist (Disney/Tapulous, Kochava, BlueKai, ...), so the race and
the thread pile-up are guaranteed over time.

Fix: all game `new WWW(http/https…)` and `WWW.LoadFromCacheOrDownload` calls are redirected to
`LinuxShim.Net`, which answers them locally with an immediate error (`file://` loads pass through;
`TR_ONLINE=1` restores the original behaviour). Threads stay at 45 for whole sessions.

## 6. Root cause: progress lost on every launch

`PlayerPrefs` on the Linux player is an in-memory XML map. `PlayerPrefs::Sync()` (dev player,
`0xaf6410`) does:

```
if (gOptions.GetModified()) Save(path) else Load(path)
```

Passing `-screen-width/-screen-height/-screen-fullscreen` makes the player write
`Screenmanager Resolution …` prefs **before** the first `Sync()`, so it *saves* a nearly empty map over the
file instead of loading it. Evidence: `UNIQUE_ID` changed on every launch; `ShowTutorial=2` present in the file
was reported missing at startup.

Fixes: the launcher never passes `-screen-*`; it seeds the window size into the prefs file instead. Separately,
every game `PlayerPrefs.Set*/Delete*/Save` is routed through `LinuxShim.Prefs`, which flushes to disk within
about a second, matching Android's commit-on-write behaviour, so a crash can no longer lose progress.

## 7. Input

The game ships `TouchInput` (swipes, accelerometer tilt) plus an unused `PCInput` with developer debug shortcuts.
`DirectSwipeDetector` already turns mouse drags into swipes, so the port keeps `TouchInput` and adds a
keyboard layer through two hooks (`TouchInput.update` and `getAccelerometerForceX`) and a per-frame hook in
`GameController.Update`:

- arrows turn, W/Up jump, S/Down slide, A/D tilt (smoothed, auto-centering), F power;
- Space/P call the game's own `UIInGameViewControllerOz.OnPause/OnUnPaused` (pause menu, countdown);
- Enter calls `ResurrectMenu.OnGemButtonClicked` only while the Save Me prompt is active; NGUI's own Return
  "submit" (re-clicking the last selected widget) is disabled;
- M mutes via `AudioListener.volume`; F8 inverts the NGUI scroll wheel (touchpads with natural scrolling report
  the opposite direction to mice; Unity cannot tell them apart).

## 8. Desktop integration

The 5.3 player maps its X11 window without `WM_CLASS` or `_NET_WM_ICON`. `trwindow.so` (`LD_PRELOAD`) hooks
`XMapWindow`/`XMapRaised` and sets class `TempleRunOz`, the title and the APK's launcher icon, so the taskbar
matches the `.desktop` entry (`StartupWMClass=TempleRunOz`). The launcher also holds a `flock`, because two
instances would share and corrupt the same prefs and save files.

## 9. Diagnostics

- In-game (`LinuxShim.Perf`): every 2 s, FPS, worst frame, frames over 20/33/50/100 ms, Mono heap, GC count,
  thread count and game state; with `TR_DEBUG=1`, also keys, actions and prefs writes.
- External (`monitor.py`): RSS/PSS/USS/swap, GPU memory and render-engine busy % (DRM fdinfo), CPU, clocks,
  temperature, disk I/O, faults, context switches, system memory, battery, and the main-thread heartbeat age.
- Freeze catcher: if the heartbeat stops for 8 s while the process lives, it records per-thread CPU/state,
  gdb backtraces of all threads, C# method names for JIT frames (`mono_jit_info_table_find` +
  `mono_method_full_name`, only for addresses inside anonymous executable mappings, with `unwindonsignal`), and
  engine symbols via the dev player. `TR_DEBUG=1` makes the game call `prctl(PR_SET_PTRACER, ANY)` so this works
  under Yama `ptrace_scope=1`.

Typical session (Intel UHD / i3-1115G4): 60 FPS in runs, ~200 MB private memory, ~90 MB GPU memory,
~30 % of one core, 45 threads.

## 10. Open items

- One unexplained freeze was reported (main thread stopped at a game-over screen; the last log line was Unity
  starting Enlighten worker threads). It has not recurred since the network fix; the freeze catcher is
  enabled by default in the menu entry to capture it if it does.
- Not exercised in depth: store and character screens, travel to other worlds, very long sessions, fullscreen.
- Occasional 0.1–0.3 s hitches on screen transitions; about 1.5 s on first load.
