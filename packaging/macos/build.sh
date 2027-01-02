#!/bin/sh
# Builds dist/Moniswitch-<version>-macos-arm64.dmg. Runs on a Mac with an Apple processor,
# the .NET 10 SDK and Apple's command line tools.
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
set -eu
cd "$(dirname "$0")/../.."
. packaging/common.sh

# m1ddc 1.3.4. The commit is checked, because a tag can be moved.
m1ddc_commit=13d3c78010cf0d6e04cbfd5875cf55c2eaa2d5c7

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p dist
name="Moniswitch-$label-macos-arm64"
bundle="$work/image/Moniswitch.app"

mkdir -p "$bundle/Contents/Resources"
publish osx-arm64 "$bundle/Contents/MacOS"
# Code signing wants only programs in MacOS.
mv "$bundle/Contents/MacOS/licenses" "$bundle/Contents/Resources/licenses"

git init -q "$work/m1ddc"
git -C "$work/m1ddc" fetch -q --depth 1 https://github.com/waydabber/m1ddc.git "$m1ddc_commit"
git -C "$work/m1ddc" checkout -q FETCH_HEAD
[ "$(git -C "$work/m1ddc" rev-parse HEAD)" = "$m1ddc_commit" ]
make -C "$work/m1ddc"
cp "$work/m1ddc/m1ddc" "$bundle/Contents/MacOS/m1ddc"

python3 packaging/macos/icon.py assets/Moniswitch.ico "$work/Moniswitch.iconset"
iconutil -c icns "$work/Moniswitch.iconset" -o "$bundle/Contents/Resources/Moniswitch.icns"
sed "s/@VERSION@/$version/g" packaging/macos/Info.plist > "$bundle/Contents/Info.plist"
plutil -lint "$bundle/Contents/Info.plist"

# An ad hoc signature. Apple processors refuse programs without any, and
# macOS still asks the person to approve an app Apple has not checked.
codesign --force --deep --sign - "$bundle"
codesign --verify --deep --strict "$bundle"

ln -s /Applications "$work/image/Applications"
hdiutil create -quiet -ov -volname Moniswitch -srcfolder "$work/image" -format UDZO "dist/$name.dmg"
(cd dist && shasum -a 256 "$name.dmg" > "$name.sha256" && cat "$name.sha256")
