# Shared by the package scripts. Call it with the repository as the current folder.
# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Directory.Build.props)
label="$version${MONISWITCH_LABEL:+-$MONISWITCH_LABEL}"
packages="${NUGET_PACKAGES:-$HOME/.nuget/packages}"

# publish <runtime> <folder>: the app with its own .NET, and every licence it needs.
publish() {
    # Linux without ICU installed would stop at the first line otherwise.
    dotnet publish src/Moniswitch.App -c Release -r "$1" --self-contained true -m:2 \
        -p:DebugType=None -p:DebugSymbols=false -p:InvariantGlobalization=true -o "$2"
    mkdir -p "$2/licenses"
    cp LICENSE "$2/licenses/Moniswitch-GPL-3.0.txt"
    cp packaging/THIRD-PARTY-NOTICES.txt "$2/licenses/"
    for name in "microsoft.netcore.app.runtime.$1" skiasharp harfbuzzsharp; do
        found=0
        for file in "$packages/$name"/*/LICENSE* "$packages/$name"/*/THIRD-PARTY*; do
            [ -f "$file" ] || continue
            cp "$file" "$2/licenses/$name-$(basename "$file")"
            found=1
        done
        [ "$found" = 1 ] || { echo "No licence found for $name" >&2; exit 1; }
    done
}
