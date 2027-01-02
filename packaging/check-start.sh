#!/bin/sh
# Starts an installed Moniswitch on a build machine, which has no real monitor, and looks
# whether it opens, stays open and answers a second copy. Use: check-start.sh <program> <name>
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
set -eu

"$1" &
pid=$!
trap 'kill "$pid" 2> /dev/null || true' EXIT
sleep 12
kill -0 "$pid" || { echo "Moniswitch closed by itself." >&2; exit 1; }

# The picture helps a person judge the window. Some machines do not allow one.
if command -v screencapture > /dev/null; then
    screencapture -x "dist/$2-start.png" || echo "No picture."
else
    import -window root "dist/$2-start.png" || echo "No picture."
fi

"$1" --swap || { echo "The running copy did not answer." >&2; exit 1; }
sleep 3
kill -0 "$pid" || { echo "Moniswitch closed after --swap." >&2; exit 1; }
echo "Moniswitch opens, stays open and answers."
