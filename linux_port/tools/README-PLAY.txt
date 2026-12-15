Temple Run: Oz — native Linux port (Unity 5.3.5f1, x86_64)
===========================================================

Personal use only: this folder contains Disney's game data and Unity's player.

INSTALL
  1. Extract anywhere, e.g.   tar -xf TempleRunOz-Linux-x86_64-*.tar.zst -C ~/Games
  2. Add it to the app menu:  ~/Games/TempleRunOz-Linux/install.sh
     (re-run install.sh if you move the folder; ./install.sh --uninstall removes the menu entry)
  Or run it directly:          ~/Games/TempleRunOz-Linux/TempleRunOz.sh

REQUIREMENTS
  x86_64 Linux, OpenGL 3.2+ core profile (Mesa is fine), X11 or Wayland with Xwayland,
  PulseAudio or PipeWire-Pulse. Optional: python3 + gdb for the health monitor / freeze catcher.

CONTROLS
  Turn left / right ........ Left / Right arrows     (or swipe)
  Jump ..................... W / Up                  (or swipe up)
  Slide .................... S / Down                (or swipe down)
  Tilt left / right ........ hold A / D
  Pause / resume ........... Space or P
  Save Me (continue) ....... Enter, only while the Save Me prompt is shown
  Mute / unmute ............ M   (remembered)
  Use power ................ F   (or double-click)
  Menu scroll direction .... F8  (remembered; touchpads with natural scrolling vs. mice)
  Back ..................... Escape

SAVES AND LOGS
  Progress, settings, Player.log: ~/.config/unity3d/Disney/TempleRunOz/
  Health log (when started from the menu entry): <this folder>/logs/monitor-*.csv
  Freeze captures (if the game ever stops responding): <this folder>/logs/freeze-*.txt
  Summary of the last session:  python3 tools/report.py

OPTIONS (environment variables)
  TR_WIDTH=720 TR_HEIGHT=1280   window size        TR_FPS=30 | vsync   frame-rate cap
  TR_DEBUG=1                    trace input + allow the freeze catcher to attach
  TR_MONITOR=1                  record a health log for this session
  The menu entry uses TR_DEBUG=1 TR_MONITOR=1; right-click it for "Play without diagnostics".

NOTES
  Online features (Disney/Tapulous servers, ads, purchases, Facebook, leaderboards) no longer exist
  and are answered offline. Only one copy of the game can run at a time (they share the save files).
