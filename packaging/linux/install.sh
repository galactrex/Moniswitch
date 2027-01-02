#!/bin/sh
# Installs Moniswitch for your account only. Run it as yourself, not with sudo.
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
set -eu

data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/lib/moniswitch"
link="$HOME/.local/bin/moniswitch"
entry="$data/applications/moniswitch.desktop"
icon="$data/icons/hicolor/scalable/apps/moniswitch.svg"

if [ "$(id -u)" = 0 ]; then
    echo "Run this as your normal user, without sudo." >&2
    exit 1
fi

remove() {
    # Only a folder that holds Moniswitch is ever deleted.
    if [ -e "$app" ]; then
        [ -f "$app/Moniswitch.dll" ] || { echo "$app is not Moniswitch. Nothing was changed." >&2; exit 1; }
        rm -rf "$app"
    fi
    rm -f "$link" "$entry" "$icon"
}

case "${1:-}" in
--uninstall)
    remove
    rm -f "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/moniswitch.desktop"
    echo "Moniswitch is removed. Your settings are still in $data/Moniswitch."
    exit 0
    ;;
"") ;;
*)
    echo "Use: sh install.sh [--uninstall]" >&2
    exit 2
    ;;
esac

here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
[ -f "$here/app/Moniswitch.dll" ] || { echo "Unpack the whole archive first." >&2; exit 1; }
remove
mkdir -p "$(dirname "$app")" "$(dirname "$link")" "$(dirname "$entry")" "$(dirname "$icon")"
cp -R "$here/app" "$app"
ln -s "$app/Moniswitch" "$link"
# Desktops do not always have ~/.local/bin on their PATH.
sed "s|^Exec=.*|Exec=\"$app/Moniswitch\"|" "$here/moniswitch.desktop" > "$entry"
cp "$here/moniswitch-mark.svg" "$icon"

echo "Moniswitch is installed. Open it from your app menu, or run $link"
if ! command -v ddcutil > /dev/null; then
    echo "One thing is missing: install ddcutil with your package manager."
fi
