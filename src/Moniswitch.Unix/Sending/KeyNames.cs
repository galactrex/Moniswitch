// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Core;

namespace Moniswitch.Unix.Sending;

/// <summary>Translates keys into the numbers that Deskflow and Waynergy understand.</summary>
public static class KeyNames
{
    public const int Shift = 0x0001;
    public const int Control = 0x0002;
    public const int Alt = 0x0004;
    public const int Super = 0x0010;
    public const int AltGr = 0x0020;
    public const int CapsLock = 0x1000;
    public const int NumLock = 0x2000;

    // Accents that wait for the next letter, from the keysym 0xFE50 on.
    private static readonly ushort[] Accents =
        [0x0300, 0x0301, 0x0302, 0x0303, 0x0304, 0x0306, 0x0307, 0x0308, 0x030A, 0x030B, 0x030C, 0x0327, 0x0328];

    private static readonly Dictionary<uint, ushort> Others = new()
    {
        [0xFE03] = 0xEF7E, // AltGr
        [0xFE20] = 0xEE20, // Shift and Tab
        [0x1008FF11] = 0xE0AE, // Volume down
        [0x1008FF12] = 0xE0AD, // Mute
        [0x1008FF13] = 0xE0AF, // Volume up
        [0x1008FF14] = 0xE0B3, // Play
        [0x1008FF15] = 0xE0B2, // Stop
        [0x1008FF16] = 0xE0B1, // Previous
        [0x1008FF17] = 0xE0B0, // Next
        [0x1008FF26] = 0xE0A6, // Back
        [0x1008FF27] = 0xE0A7 // Forward
    };

    // These keys send two codes on a PC keyboard, and receivers expect the second with 0x100 added.
    private static readonly Dictionary<int, ushort> Extended = new()
    {
        [96] = 0x11C, [97] = 0x11D, [98] = 0x135, [99] = 0x137, [100] = 0x138, [102] = 0x147, [103] = 0x148,
        [104] = 0x149, [105] = 0x14B, [106] = 0x14D, [107] = 0x14F, [108] = 0x150, [109] = 0x151, [110] = 0x152,
        [111] = 0x153, [113] = 0x120, [114] = 0x12E, [115] = 0x130, [125] = 0x15B, [126] = 0x15C, [127] = 0x15D,
        [163] = 0x119, [164] = 0x122, [165] = 0x110, [166] = 0x124
    };

    // Where a letter or digit is on a US keyboard.
    private static readonly Dictionary<Keys, int> Places = new[] { (2, "1234567890"), (16, "QWERTYUIOP"), (30, "ASDFGHJKL"), (44, "ZXCVBNM") }
        .SelectMany(row => row.Item2.Select((key, index) => (Key: (Keys)key, Code: row.Item1 + index)))
        .ToDictionary(item => item.Key, item => item.Code);

    private static readonly Dictionary<Keys, uint> Named = new()
    {
        [Keys.Back] = 0xFF08, [Keys.Tab] = 0xFF09, [Keys.Enter] = 0xFF0D, [Keys.Escape] = 0xFF1B, [Keys.Space] = ' ',
        [Keys.PageUp] = 0xFF55, [Keys.PageDown] = 0xFF56, [Keys.End] = 0xFF57, [Keys.Home] = 0xFF50,
        [Keys.Left] = 0xFF51, [Keys.Up] = 0xFF52, [Keys.Right] = 0xFF53, [Keys.Down] = 0xFF54,
        [Keys.Insert] = 0xFF63, [Keys.Delete] = 0xFFFF, [Keys.OemSemicolon] = ';', [Keys.Oemplus] = '=',
        [Keys.Oemcomma] = ',', [Keys.OemMinus] = '-', [Keys.OemPeriod] = '.', [Keys.OemQuestion] = '/',
        [Keys.Oemtilde] = '`', [Keys.OemOpenBrackets] = '[', [Keys.OemPipe] = '\\', [Keys.OemCloseBrackets] = ']',
        [Keys.OemQuotes] = '\''
    };

    /// <summary>The key's name on the wire, or 0 when receivers have none for it.</summary>
    public static ushort Id(uint symbol, uint character) => symbol switch
    {
        >= 0xFF00 and <= 0xFFFF => (ushort)(symbol - 0x1000),
        >= 0xFE50 and < 0xFE5D => Accents[symbol - 0xFE50],
        _ when Others.TryGetValue(symbol, out var id) => id,
        _ => character is >= 0x20 and <= 0xFFFF ? (ushort)character : (ushort)0
    };

    /// <summary>The key's place, by which receivers know which key to let go.</summary>
    public static ushort Place(int code) =>
        Extended.TryGetValue(code, out var place) ? place
        : code is > 0 and < 96 ? (ushort)code
        : (ushort)(0x200 | (code & 0x1FF));

    public static int ModifierOf(uint symbol) => symbol switch
    {
        0xFFE1 or 0xFFE2 => Shift,
        0xFFE3 or 0xFFE4 => Control,
        0xFFE9 or 0xFFEA or 0xFFE7 or 0xFFE8 => Alt,
        0xFFEB or 0xFFEC => Super,
        0xFE03 => AltGr,
        _ => 0
    };

    /// <summary>True when this key completes the shortcut. It is the way back, so it must work with every keyboard layout.</summary>
    public static bool Matches(HotkeyBinding binding, uint plain, int code, int modifiers) =>
        (modifiers & (Shift | Control | Alt | Super | AltGr)) ==
            ((binding.Shift ? Shift : 0) | (binding.Control ? Control : 0) | (binding.Alt ? Alt : 0)) &&
        binding.Key switch
        {
            // A Russian or Greek layout has no M, so there the key's place counts.
            >= Keys.A and <= Keys.Z => IsLatin(plain) ? plain == (uint)binding.Key + 32 : Places[binding.Key] == code,
            // A French layout types digits only with Shift.
            >= Keys.D0 and <= Keys.D9 => plain == (uint)binding.Key || Places[binding.Key] == code,
            >= Keys.F1 and <= Keys.F24 => plain == 0xFFBE + (uint)(binding.Key - Keys.F1),
            _ => plain == Named.GetValueOrDefault(binding.Key)
        };

    private static bool IsLatin(uint symbol) => symbol < 0x100;
}
