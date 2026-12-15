#!/usr/bin/env bash
# Install (or remove with --uninstall) the app-menu entry and icons for this Temple Run: Oz build.
# Run from the build/package directory: ./install.sh
set -euo pipefail
DIR="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
APPS="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
ICONS="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor"
DESKTOP="$APPS/templerunoz.desktop"

if [ "${1:-}" = "--uninstall" ]; then
    rm -f "$DESKTOP"
    find "$ICONS" -name templerunoz.png -delete 2>/dev/null || true
    echo "Removed menu entry and icons (game files and saves in ~/.config/unity3d/Disney/TempleRunOz are kept)."
    exit 0
fi

[ -x "$DIR/TempleRunOz.sh" ] || { echo "run this from the game directory" >&2; exit 1; }
mkdir -p "$APPS"
cp -r "$DIR/share/icons/hicolor/." "$ICONS/"
cat > "$DESKTOP" <<DESK
[Desktop Entry]
Type=Application
Name=Temple Run: Oz
GenericName=Endless Runner
Comment=Temple Run: Oz — native Linux port (Unity 5.3.5f1)
Exec=env TR_DEBUG=1 TR_MONITOR=1 "$DIR/TempleRunOz.sh"
Path=$DIR
Icon=templerunoz
Terminal=false
Categories=Game;ActionGame;
Keywords=temple;run;oz;runner;
StartupWMClass=TempleRunOz
StartupNotify=false
Actions=plain;

[Desktop Action plain]
Name=Play without diagnostics
Exec="$DIR/TempleRunOz.sh"
DESK
chmod +x "$DESKTOP"
command -v update-desktop-database >/dev/null && update-desktop-database "$APPS" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t "$ICONS" >/dev/null 2>&1 || true
command -v kbuildsycoca6 >/dev/null && kbuildsycoca6 >/dev/null 2>&1 || true
echo "Installed: $DESKTOP -> $DIR"
