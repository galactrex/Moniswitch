// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;

namespace Moniswitch.Core;

/// <summary>Takes addresses, account names and folders out of messages other programs wrote.</summary>
public static partial class PrivateText
{
    public static string Hide(string text, LanCanvasSettings canvas)
    {
        text = Folder().Replace(text, "a hidden folder");
        text = Account().Replace(text, "the Linux computer");
        foreach (var name in new[] { canvas.LinuxHost, canvas.LinuxUser }.Where(item => !string.IsNullOrWhiteSpace(item)))
        {
            text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(name)}(?!\w)", "(hidden)", RegexOptions.IgnoreCase);
        }

        return Address().Replace(text, "(hidden)");
    }

    // Folders can hold spaces, so everything up to a quote or the line's end goes.
    [GeneratedRegex(@"(?:\b[A-Za-z]:\\|\\\\|(?<![\w./])/(?=\w+/))[^'""\r\n]*")]
    private static partial Regex Folder();

    [GeneratedRegex(@"[^\s@'""]+@[^\s@'"":]+")]
    private static partial Regex Account();

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}\b|(?<![\w:])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{1,4}(?![\w:])")]
    private static partial Regex Address();
}
