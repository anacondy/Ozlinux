#!/usr/bin/env bash
# One-time setup: fetch Unity 5.3.5f1 (build 960ebf59018a) Linux player + class libraries from Unity's CDN,
# extract them into vendor/, and populate ref/ for compiling the shim. Needs: curl, bsdtar, python3.
# Expects the APK extracted at ../unpacked (unzip temple-run-oz.apk -d ../unpacked).
set -euo pipefail
PORT="$(cd "$(dirname "$0")/.." && pwd)"
V="$PORT/vendor"
CDN="https://download.unity3d.com/download_unity"
PKG="UnitySetup-Linux-Support-for-Editor-5.3.5f1.pkg"
DEB="unity-editor-5.3.5f1.deb"
MONO2="opt/Unity/Editor/Data/Mono/lib/mono/2.0"
APKDATA="$PORT/../unpacked/assets/bin/Data/Managed"

[ -d "$APKDATA" ] || { echo "extract the APK to $PORT/../unpacked first" >&2; exit 1; }
mkdir -p "$V"

if [ ! -x "$V/LinuxSupport/Variations/linux64_withgfx_nondevelopment_mono/LinuxPlayer" ]; then
    [ -f "$V/$PKG" ] || curl -fL -o "$V/$PKG" "$CDN/960ebf59018a/MacEditorTargetInstaller/$PKG"
    tmp="$(mktemp -d)"
    bsdtar -xf "$V/$PKG" -C "$tmp"
    mkdir -p "$V/LinuxSupport"
    bsdtar -xf "$tmp"/*/Payload -C "$V/LinuxSupport"
    rm -rf "$tmp"
fi

if [ ! -f "$V/editor/$MONO2/mscorlib.dll" ]; then
    [ -f "$V/$DEB" ] || curl -fL -o "$V/$DEB" "$CDN/linux/unity-editor-5.3.5f1+20160525_amd64.deb"
    mkdir -p "$V/editor"
    bsdtar -xOf "$V/$DEB" 'data.tar*' | bsdtar -xf - -C "$V/editor" "$MONO2/*"
fi

mkdir -p "$PORT/ref"
cp "$APKDATA"/*.dll "$PORT/ref/"
cp "$V/LinuxSupport/Variations/linux64_withgfx_development_mono/Data/Managed/UnityEngine.dll" "$PORT/ref/"
cp "$V/editor/$MONO2"/{mscorlib,System,System.Core}.dll "$PORT/ref/"

if [ ! -x "$PORT/tools/.venv/bin/python" ]; then
    python3 -m venv "$PORT/tools/.venv"
    "$PORT/tools/.venv/bin/pip" install -q -r "$PORT/tools/requirements.txt"
fi
echo "setup complete: vendor/, ref/ and tools/.venv are ready (the downloaded .pkg/.deb can be deleted)"
