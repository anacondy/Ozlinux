#!/usr/bin/env bash
# Scripted test session: launch the port, run a list of actions, capture screenshots, quit.
# Usage: tools/session.sh <name> <action>...
#   wait:<sec>         sleep
#   shot:<label>       screenshot the game window -> logs/<name>_<label>.png
#   key:<keysym>       press a key (xdotool keysym, e.g. Up, Left, w, space, Escape)
#   click:<x>,<y>      left click at window-relative coordinates
#   drag:<x1>,<y1>,<x2>,<y2>  mouse swipe
set -uo pipefail
PORT="$(cd "$(dirname "$0")/.." && pwd)"
name="$1"; shift
mkdir -p "$PORT/logs"
cd "${BUILD:-$PORT/build}"
export TR_TRACE_INPUT=1
./TempleRunOz.x86_64 -force-glcore \
    -logFile "$PORT/logs/$name.log" >"$PORT/logs/$name.stdout" 2>&1 &
pid=$!

win=""
for _ in $(seq 1 60); do
    win=$(xdotool search --name "^TempleRunOz$" 2>/dev/null | tail -1)
    [ -n "$win" ] && break
    sleep 0.5
done
if [ -z "$win" ]; then
    echo "no window (exit: $(kill -0 $pid 2>/dev/null && echo running || echo dead))"
    kill $pid 2>/dev/null
    exit 1
fi
echo "window $win"

for act in "$@"; do
    if ! kill -0 "$pid" 2>/dev/null; then
        echo "player exited before: $act"
        break
    fi
    arg="${act#*:}"
    case "$act" in
        wait:*) sleep "$arg" ;;
        shot:*) import -window "$win" "$PORT/logs/${name}_${arg}.png" 2>/dev/null && echo "shot $arg" ;;
        key:*) xdotool windowactivate "$win" 2>/dev/null; xdotool keydown "$arg"; sleep 0.08; xdotool keyup "$arg" ;;
        skey:*) xdotool key --window "$win" --delay 60 "$arg" ;;
        click:*)
            IFS=, read -r x y <<<"$arg"
            xdotool mousemove --window "$win" "$x" "$y" click 1 ;;
        drag:*)
            IFS=, read -r x1 y1 x2 y2 <<<"$arg"
            xdotool mousemove --window "$win" "$x1" "$y1" mousedown 1
            for s in 1 2 3 4 5 6; do
                xdotool mousemove --window "$win" $((x1 + (x2 - x1) * s / 6)) $((y1 + (y2 - y1) * s / 6)); sleep 0.02
            done
            xdotool mouseup 1 ;;
    esac
done

kill "$pid" 2>/dev/null
wait "$pid" 2>/dev/null
echo "done"
