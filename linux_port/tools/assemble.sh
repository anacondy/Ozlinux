#!/usr/bin/env bash
# Assemble a Linux Unity 5.3.5f1 player tree from the extracted Android data.
# Inputs are read-only; output goes to linux_port/build.
set -euo pipefail

PORT="$(cd "$(dirname "$0")/.." && pwd)"
SRC="$PORT/../unpacked/assets/bin/Data"
VARIANT="${VARIANT:-linux64_withgfx_nondevelopment_mono}"
PLAYER="$PORT/vendor/LinuxSupport/Variations/$VARIANT"
OUT="${OUT:-$PORT/build}"
DATA="$OUT/TempleRunOz_Data"

rm -rf "$OUT"
mkdir -p "$DATA/Managed" "$DATA/Resources"

cp "$PLAYER/LinuxPlayer" "$OUT/TempleRunOz.x86_64"
chmod +x "$OUT/TempleRunOz.x86_64"
cp -r "$PLAYER/Data/Mono" "$DATA/Mono"
cp -r "$PLAYER/Data/Plugins" "$DATA/Plugins"

# Serialized data: copy everything except split parts, Managed, and Android-only extras.
find "$SRC" -maxdepth 1 -type f \
    ! -name '*.split[0-9]*' ! -name 'unity default resources' \
    ! -name 'settings.xml' ! -name 'splash.png' \
    -exec cp -t "$DATA" {} +

# Merge Android's 1 MB .splitN parts back into whole files.
for base in $(ls "$SRC" | sed -n 's/\.split[0-9]*$//p' | sort -u); do
    n=$(ls "$SRC" | grep -c "^$base\.split[0-9]*$")
    : > "$DATA/$base"
    for ((i = 0; i < n; i++)); do cat "$SRC/$base.split$i" >> "$DATA/$base"; done
done

# Built-in resources: Linux "unity default resources", Android unity_builtin_extra (converted later).
cp "$PLAYER/Data/Resources/unity default resources" "$DATA/Resources/"
cp "$SRC/Resources/unity_builtin_extra" "$DATA/Resources/"

# Managed: game assemblies + class libs from the APK, engine assembly from the Linux player.
cp "$SRC"/Managed/*.dll "$DATA/Managed/"
cp "$PLAYER/Data/Managed/UnityEngine.dll" "$DATA/Managed/"
rm -f "$DATA/Managed/UnityEngine.dll.mdb"
# The APK's class libraries are bytecode-stripped; use Unity 5.3.5f1's full .NET 2.0 profile.
MONOLIB="$PORT/vendor/editor/opt/Unity/Editor/Data/Mono/lib/mono/2.0"
for lib in mscorlib System System.Core System.Xml System.Configuration System.Security Mono.Security; do
    cp "$MONOLIB/$lib.dll" "$DATA/Managed/"
done

# Patched game assemblies + LinuxShim.dll (built by tools/build_managed.sh).
if [ ! -f "$PORT/out/managed/LinuxShim.dll" ]; then
    echo "error: out/managed is missing; run tools/build_managed.sh first" >&2
    exit 1
fi
cp "$PORT"/out/managed/*.dll "$DATA/Managed/"

python3 "$PORT/tools/retarget.py" "$DATA"
"$PORT/tools/.venv/bin/python" "$PORT/tools/convert_shaders.py" "$DATA" | tail -1

# Desktop integration: launcher icon from the APK + window helper (WM_CLASS / title / icon).
"$PORT/tools/.venv/bin/python" "$PORT/tools/make_icons.py" "$PORT/../unpacked/res" "$OUT/share"
gcc -shared -fPIC -O2 -Wall -I"$OUT/share" -o "$OUT/trwindow.so" "$PORT/tools/trwindow/trwindow.c" -lX11 -ldl
rm -f "$OUT/share/icon_data.h"

# Health tools travel with the build (stdlib-only Python).
mkdir -p "$OUT/tools"
cp "$PORT/tools/monitor.py" "$PORT/tools/report.py" "$PORT/tools/symmap.py" "$OUT/tools/"
cp "$PORT/tools/install-desktop.sh" "$OUT/install.sh"
chmod +x "$OUT/install.sh"

cp "$PORT/tools/TempleRunOz.sh" "$OUT/"
chmod +x "$OUT/TempleRunOz.sh"

echo "Assembled $VARIANT -> $OUT"
