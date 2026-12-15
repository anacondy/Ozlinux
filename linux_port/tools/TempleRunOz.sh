#!/usr/bin/env bash
# Launcher for the Temple Run: Oz Linux port (copied into the build root by assemble.sh).
#
# Do not pass -screen-width/-screen-height/-screen-fullscreen: Unity 5.3's Linux player stores them as
# PlayerPrefs before its first PlayerPrefs::Sync(), sees the prefs as modified and then SAVES over the
# prefs file instead of LOADING it (all progress kept in PlayerPrefs is lost every launch).
# The window size is seeded into the prefs file instead. Change it with TR_WIDTH / TR_HEIGHT.
cd "$(dirname "$(readlink -f "$0")")"
PREFS_DIR="$HOME/.config/unity3d/Disney/TempleRunOz"
PREFS="$PREFS_DIR/prefs"
W="${TR_WIDTH:-576}"
H="${TR_HEIGHT:-1024}"
mkdir -p "$PREFS_DIR"
if [ ! -s "$PREFS" ]; then
    printf '<unity_prefs version_major="1" version_minor="1">\n</unity_prefs>\n' > "$PREFS"
fi
set_pref() {  # name value: replace or insert an int pref
    if grep -q "<pref name=\"$1\" " "$PREFS"; then
        sed -i "s#<pref name=\"$1\" type=\"int\">[^<]*</pref>#<pref name=\"$1\" type=\"int\">$2</pref>#" "$PREFS"
    else
        sed -i "s#</unity_prefs>#\t<pref name=\"$1\" type=\"int\">$2</pref>\n</unity_prefs>#" "$PREFS"
    fi
}
if [ -n "${TR_WIDTH:-}" ] || ! grep -q 'Screenmanager Resolution Width' "$PREFS"; then
    set_pref "Screenmanager Resolution Width" "$W"
    set_pref "Screenmanager Resolution Height" "$H"
    set_pref "Screenmanager Is Fullscreen mode" 0
fi
# One instance at a time: two players share (and would corrupt) the same prefs/save files.
exec 9>"$PREFS_DIR/.instance.lock"
if ! flock -n 9; then
    echo "Temple Run: Oz is already running." >&2
    exit 1
fi
# TR_MONITOR=1: record a health log for this session (logs/monitor-*.csv; freeze capture needs TR_DEBUG=1).
if [ "${TR_MONITOR:-0}" = 1 ] && [ -f tools/monitor.py ]; then
    mkdir -p logs
    nohup python3 -u tools/monitor.py --once >> logs/monitor-live.txt 2>&1 9>&- &
fi
# Window class/title/icon for the desktop (see tools/trwindow/trwindow.c).
if [ -f ./trwindow.so ]; then
    export LD_PRELOAD="$PWD/trwindow.so${LD_PRELOAD:+:$LD_PRELOAD}"
fi
exec ./TempleRunOz.x86_64 -force-glcore \
    -logFile "${TR_LOG:-$PREFS_DIR/Player.log}" "$@"
