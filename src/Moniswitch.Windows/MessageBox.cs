// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;

namespace Moniswitch.Windows;

/// <summary>For the errors that happen before or after there is a window.</summary>
public static class MessageBox
{
    private const uint IconError = 0x10;

    public static void ShowError(string text) => _ = Show(IntPtr.Zero, text, "Moniswitch", IconError);

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int Show(IntPtr owner, string text, string caption, uint kind);
}
