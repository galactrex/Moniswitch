// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Core;

/// <summary>
/// Keys a shortcut can use. The values are Windows virtual key codes, which is
/// how settings.json has always stored them.
/// </summary>
[Flags]
public enum Keys
{
    None = 0,
    Back = 0x08, Tab = 0x09, Enter = 0x0D, ShiftKey = 0x10, ControlKey = 0x11, Menu = 0x12,
    Escape = 0x1B, Space = 0x20, PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24,
    Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Insert = 0x2D, Delete = 0x2E,
    D0 = 0x30, D9 = 0x39,
    A = 0x41, M = 0x4D, Z = 0x5A,
    LWin = 0x5B, RWin = 0x5C,
    F1 = 0x70, F23 = 0x86, F24 = 0x87,
    LShiftKey = 0xA0, RShiftKey = 0xA1, LControlKey = 0xA2, RControlKey = 0xA3, LMenu = 0xA4, RMenu = 0xA5,
    OemSemicolon = 0xBA, Oemplus = 0xBB, Oemcomma = 0xBC, OemMinus = 0xBD, OemPeriod = 0xBE,
    OemQuestion = 0xBF, Oemtilde = 0xC0, OemOpenBrackets = 0xDB, OemPipe = 0xDC, OemCloseBrackets = 0xDD,
    OemQuotes = 0xDE,
    KeyCode = 0xFFFF,
    Shift = 0x10000, Control = 0x20000, Alt = 0x40000,
    Modifiers = unchecked((int)0xFFFF0000)
}
