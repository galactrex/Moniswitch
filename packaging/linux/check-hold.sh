#!/bin/sh
# Presses pretend keys on a desktop without a screen and looks whether moniswitch-hold reports
# them and lets go again. Use: check-hold.sh <moniswitch-hold> x11|wayland
# Needs xdotool for X11, and wtype in a wlroots desktop such as Sway for Wayland.
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
set -eu

work=$(mktemp -d)
helper=
trap 'kill $helper 2> /dev/null || true; rm -rf "$work"' EXIT
mkfifo "$work/stop"

expect() {
    tries=0
    until grep -q "$1" "$work/heard"; do
        tries=$((tries + 1))
        if [ "$tries" -gt 50 ]; then
            echo "Missing: $1. Heard:" >&2
            cat "$work/heard" "$work/problem" >&2
            exit 1
        fi
        sleep 0.1
    done
}

"$1" --check
if [ "$2" = wayland ]; then
    # This desktop has no keyboard until wtype brings one, and it takes it away at the end.
    wtype -s 4000 -P Control_L -k a -p Control_L -s 2000 &
    sleep 1
fi
"$1" < "$work/stop" > "$work/heard" 2> "$work/problem" &
helper=$!
exec 3> "$work/stop"
expect '^held$'
if [ "$2" = x11 ]; then
    xdotool keydown ctrl key a keyup ctrl
    xdotool mousemove_relative 40 10
    xdotool click 1 click 4
    expect '^m '
    expect '^b 1 1$'
    expect '^b 1 0$'
    expect '^w 0 120$'
fi
expect '^k d [0-9]* 65507 '
expect '^k d [0-9]* 97 97 97 '
expect '^k u [0-9]* 97 '
expect '^k u [0-9]* 65507 '

# The pipe closes, as it does when Moniswitch ends.
exec 3>&-
wait "$helper" || { echo "It ended with an error." >&2; cat "$work/problem" >&2; exit 1; }
helper=
tail -n 1 "$work/heard" | grep -q '^lost$'
echo "moniswitch-hold reports keys on $2 and lets go."
