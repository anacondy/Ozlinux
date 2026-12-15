#!/usr/bin/env bash
# Build a single self-contained, relocatable package of the release build:
#   dist/TempleRunOz-Linux-x86_64-<date>.tar.zst   (contains TempleRunOz-Linux/)
# The package includes Disney game data and Unity's player: for personal use only, do not publish it.
set -euo pipefail
PORT="$(cd "$(dirname "$0")/.." && pwd)"
BUILD="$PORT/build"
STAGE="$PORT/dist/stage/TempleRunOz-Linux"
NAME="TempleRunOz-Linux-x86_64-$(date +%Y%m%d)"

[ -x "$BUILD/TempleRunOz.x86_64" ] || { echo "no release build; run tools/assemble.sh first" >&2; exit 1; }
rm -rf "$PORT/dist/stage"
mkdir -p "$STAGE"
# Everything except per-machine logs.
tar -C "$BUILD" --exclude=./logs -cf - . | tar -C "$STAGE" -xf -
cp "$PORT/tools/README-PLAY.txt" "$STAGE/README.txt"

cd "$PORT/dist/stage"
if command -v zstd >/dev/null; then
    out="$PORT/dist/$NAME.tar.zst"
    tar -cf - TempleRunOz-Linux | zstd -19 -T0 -q -f -o "$out"
else
    out="$PORT/dist/$NAME.tar.gz"
    tar -czf "$out" TempleRunOz-Linux
fi
(cd "$PORT/dist" && sha256sum "$(basename "$out")" > "$(basename "$out").sha256")
rm -rf "$PORT/dist/stage"
echo "package: $out ($(du -h "$out" | cut -f1))"
