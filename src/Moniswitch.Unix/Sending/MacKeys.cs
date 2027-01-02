// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Unix.Sending;

/// <summary>Where each key of a Mac is, by the numbers Linux uses for the same places.</summary>
public static class MacKeys
{
    // The letters, digits and signs, in the order of Apple's numbers 0 to 50.
    private static readonly int[] Typing =
    [
        30, 31, 32, 33, 35, 34, 44, 45, 46, 47, 86, 48, 16, 17, 18, 19, 21, 20, 2, 3, 4, 5, 7, 6, 13, 10, 8, 12, 9, 11,
        27, 24, 22, 26, 23, 25, 28, 38, 36, 40, 37, 39, 43, 51, 53, 49, 50, 52, 15, 57, 41
    ];

    private static readonly Dictionary<int, (int Code, uint Symbol)> Named = new()
    {
        [36] = (28, 0xFF0D), [48] = (15, 0xFF09), [51] = (14, 0xFF08), [53] = (1, 0xFF1B),
        // Modifiers, left and right.
        [55] = (125, 0xFFEB), [54] = (126, 0xFFEC), [56] = (42, 0xFFE1), [60] = (54, 0xFFE2),
        [58] = (56, 0xFFE9), [61] = (100, 0xFE03), [59] = (29, 0xFFE3), [62] = (97, 0xFFE4),
        // Number pad.
        [82] = (82, 0xFFB0), [83] = (79, 0xFFB1), [84] = (80, 0xFFB2), [85] = (81, 0xFFB3), [86] = (75, 0xFFB4),
        [87] = (76, 0xFFB5), [88] = (77, 0xFFB6), [89] = (71, 0xFFB7), [91] = (72, 0xFFB8), [92] = (73, 0xFFB9),
        [65] = (83, 0xFFAE), [67] = (55, 0xFFAA), [69] = (78, 0xFFAB), [75] = (98, 0xFFAF), [76] = (96, 0xFF8D),
        [78] = (74, 0xFFAD), [81] = (117, 0xFFBD), [71] = (69, 0xFF7F),
        // F1 to F20.
        [122] = (59, 0xFFBE), [120] = (60, 0xFFBF), [99] = (61, 0xFFC0), [118] = (62, 0xFFC1), [96] = (63, 0xFFC2),
        [97] = (64, 0xFFC3), [98] = (65, 0xFFC4), [100] = (66, 0xFFC5), [101] = (67, 0xFFC6), [109] = (68, 0xFFC7),
        [103] = (87, 0xFFC8), [111] = (88, 0xFFC9), [105] = (183, 0xFFCA), [107] = (184, 0xFFCB), [113] = (185, 0xFFCC),
        [106] = (186, 0xFFCD), [64] = (187, 0xFFCE), [79] = (188, 0xFFCF), [80] = (189, 0xFFD0), [90] = (190, 0xFFD1),
        // Help is where a PC has Insert.
        [114] = (110, 0xFF63), [117] = (111, 0xFFFF), [115] = (102, 0xFF50), [119] = (107, 0xFF57),
        [116] = (104, 0xFF55), [121] = (109, 0xFF56), [123] = (105, 0xFF51), [124] = (106, 0xFF53),
        [125] = (108, 0xFF54), [126] = (103, 0xFF52)
    };

    /// <param name="typed">What the key types with the modifiers that are down, or 0.</param>
    /// <param name="plain">What it types without any.</param>
    public static CapturedKey? Translate(KeyMove move, int key, char typed, char plain, bool capsLock)
    {
        var locks = capsLock ? KeyNames.CapsLock : 0;
        if (Named.TryGetValue(key, out var named))
        {
            // A Mac's number pad always types numbers.
            return new(move, named.Code, named.Symbol, 0, named.Symbol, locks | (named.Symbol is >= 0xFFAA and <= 0xFFB9 ? KeyNames.NumLock : 0));
        }

        var code = key >= 0 && key < Typing.Length ? Typing[key] : key switch { 93 => 124, 94 => 89, _ => 0 };
        return code == 0 ? null : new(move, code, SymbolOf(typed), typed, SymbolOf(plain), locks);
    }

    // X11 names the characters after Latin-1 by their Unicode number.
    private static uint SymbolOf(char character) => character < 0x100 ? character : 0x01000000u | character;
}
