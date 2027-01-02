#!/bin/sh
# Builds moniswitch-hold. Use: build.sh <folder>
# Needs a C compiler, wayland-scanner and the development files named below.
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
set -eu
out=$(cd "$1" && pwd)
cd "$(dirname "$0")"
packages="wayland-client xkbcommon x11 xi"
pkg-config --exists --print-errors $packages wayland-protocols wlr-protocols

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
stable=$(pkg-config --variable=pkgdatadir wayland-protocols)
wlr=$(pkg-config --variable=pkgdatadir wlr-protocols)
for xml in \
    "$stable/stable/xdg-shell/xdg-shell.xml" \
    "$stable/unstable/pointer-constraints/pointer-constraints-unstable-v1.xml" \
    "$stable/unstable/relative-pointer/relative-pointer-unstable-v1.xml" \
    "$stable/unstable/keyboard-shortcuts-inhibit/keyboard-shortcuts-inhibit-unstable-v1.xml" \
    "$wlr/unstable/wlr-layer-shell-unstable-v1.xml"; do
    name=$(basename "$xml" .xml)
    wayland-scanner client-header "$xml" "$work/$name.h"
    wayland-scanner private-code "$xml" "$work/$name.c"
    sed -n "/<copyright>/,/<\/copyright>/p" "$xml" >> "$work/protocols.txt"
done
# shellcheck disable=SC2046,SC2086
cc -std=c11 -O2 -Wall -Wextra -Werror -D_GNU_SOURCE -fstack-protector-strong -I. -I"$work" \
    main.c x11.c wayland.c "$work"/*.c $(pkg-config --cflags --libs $packages) -lm -o "$out/moniswitch-hold"
# Their code is now part of the program, and so are their licences.
mkdir -p "$out/licenses"
cp "$work/protocols.txt" "$out/licenses/wayland-protocols.txt"
