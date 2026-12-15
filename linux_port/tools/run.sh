#!/usr/bin/env bash
# Run the port with a log file. Usage: tools/run.sh <logname> [timeout-seconds] [extra player args...]
PORT="$(cd "$(dirname "$0")/.." && pwd)"
name="${1:-run}"; secs="${2:-60}"; shift 2 2>/dev/null || true
mkdir -p "$PORT/logs"
cd "${BUILD:-$PORT/build}"
timeout "$secs" ./TempleRunOz.x86_64 -force-glcore \
    -logFile "$PORT/logs/$name.log" "$@" >"$PORT/logs/$name.stdout" 2>&1
echo "exit=$?"
