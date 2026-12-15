#!/usr/bin/env bash
# Build LinuxShim + TRPatcher and write patched game assemblies to out/managed.
set -euo pipefail
PORT="$(cd "$(dirname "$0")/.." && pwd)"
dotnet build "$PORT/tools/LinuxShim/LinuxShim.csproj" -c Release -o "$PORT/out/shim" -nologo -v q
dotnet build "$PORT/tools/TRPatcher/TRPatcher.csproj" -c Release -o "$PORT/out/patcher" -nologo -v q
rm -rf "$PORT/out/managed"
dotnet "$PORT/out/patcher/TRPatcher.dll" "$PORT/ref" "$PORT/out/managed" "$PORT/out/shim/LinuxShim.dll" "$PORT/out/patch_report.txt"
