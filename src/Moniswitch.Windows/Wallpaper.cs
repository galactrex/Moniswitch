// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;

namespace Moniswitch.Windows;

public static class Wallpaper
{
    private const uint GetDesktopWallpaper = 0x0073;

    /// <returns>The picture on this desktop, or null when it has a plain colour.</returns>
    public static string? TryGetPath()
    {
        var path = new char[1024];
        if (!SystemParametersInfo(GetDesktopWallpaper, (uint)path.Length, path, 0))
        {
            return null;
        }

        var text = new string(path).TrimEnd('\0');
        return File.Exists(text) ? text : null;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint size, [Out] char[] value, uint flags);
}
