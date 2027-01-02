#!/bin/sh
# Builds dist/Moniswitch-<version>-linux-x64.tar.gz and .deb. Needs the .NET 10 SDK,
# dpkg-deb and what native/linux/build.sh needs.
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
set -eu
cd "$(dirname "$0")/../.."
. packaging/common.sh

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p dist
name="Moniswitch-$label-linux-x64"

publish linux-x64 "$work/app"
sh native/linux/build.sh "$work/app"
chmod 755 "$work/app/Moniswitch" "$work/app/moniswitch-hold"

# The archive, for every distribution.
mkdir -p "$work/$name"
cp -R "$work/app" "$work/$name/app"
cp packaging/linux/install.sh packaging/linux/moniswitch.desktop assets/moniswitch-mark.svg docs/LINUX.md "$work/$name/"
chmod 755 "$work/$name/install.sh"
tar -C "$work" --owner=0 --group=0 -czf "dist/$name.tar.gz" "$name"

# The Debian and Ubuntu package.
root="$work/deb"
mkdir -p "$root/DEBIAN" "$root/usr/lib" "$root/usr/bin" "$root/usr/share/applications" "$root/usr/share/icons/hicolor/scalable/apps"
cp -R "$work/app" "$root/usr/lib/moniswitch"
ln -s ../lib/moniswitch/Moniswitch "$root/usr/bin/moniswitch"
cp packaging/linux/moniswitch.desktop "$root/usr/share/applications/"
cp assets/moniswitch-mark.svg "$root/usr/share/icons/hicolor/scalable/apps/moniswitch.svg"
# In a Debian version, ~ sorts a preview before the release it leads to.
cat > "$root/DEBIAN/control" <<CONTROL
Package: moniswitch
Version: $(echo "$label" | tr - '~')
Architecture: amd64
Maintainer: Galactrex <https://github.com/galactrex/Moniswitch/issues>
Depends: ddcutil, libc6, libstdc++6, libx11-6, libice6, libsm6, libfontconfig1, libxi6, libwayland-client0, libxkbcommon0
Section: utils
Priority: optional
Homepage: https://galactrex.com/products/moniswitch/
Description: Changes which computer your monitors show
 Shows your monitors as they stand on the desk and switches their inputs,
 one at a time or all together. Your keyboard and mouse can go with the picture.
CONTROL
chmod -R u=rwX,go=rX "$root"
dpkg-deb --root-owner-group --build "$root" "dist/$name.deb"

(cd dist && sha256sum "$name.tar.gz" "$name.deb" > "$name.sha256" && cat "$name.sha256")
