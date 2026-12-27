// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;

namespace Moniswitch.Core;

/// <summary>The names Deskflow knows both computers by.</summary>
public static partial class ScreenNames
{
    public static string Clean(string value, string fallback)
    {
        var cleaned = UnsafeCharacters().Replace(value.Trim(), "-");
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    // Deskflow compares names without case and refuses duplicates.
    public static bool Conflict(string thisName, string otherName, RemotePlatform platform) => string.Equals(
        Clean(thisName, "windows-pc"),
        Clean(otherName, RemotePlatformText.DefaultScreenName(platform)),
        StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("[^A-Za-z0-9._-]")]
    private static partial Regex UnsafeCharacters();
}
