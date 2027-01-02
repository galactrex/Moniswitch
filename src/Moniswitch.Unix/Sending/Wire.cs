// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;
using System.Text;

namespace Moniswitch.Unix.Sending;

/// <summary>
/// The messages of the network protocol that Deskflow, Barrier and Waynergy share. Written from its
/// description. Every message has its length in front and numbers with the high byte first.
/// </summary>
public static class Wire
{
    /// <summary>A receiver refuses a sender with a lower number than its own.</summary>
    public const int Major = 1, Minor = 8;
    private const int MinorWithLanguage = 8;
    public const int Longest = 4 * 1024 * 1024;
    private const string Hello = "Barrier";

    public static byte[] Greeting { get; } = [.. Encoding.ASCII.GetBytes(Hello), 0, Major, 0, Minor];
    public static byte[] KeepAlive { get; } = Text("CALV");
    public static byte[] AskSize { get; } = Text("QINF");
    public static byte[] SizeReceived { get; } = Text("CIAK");
    public static byte[] ResetOptions { get; } = Text("CROP");
    public static byte[] Leave { get; } = Text("COUT");
    public static byte[] Close { get; } = Text("CBYE");

    /// <summary>Tells the receiver to expect a sign of life every three seconds.</summary>
    public static byte[] Options { get; } =
        [.. Text("DSOP"), .. Long(2), .. Text("HBRT"), .. Long(3000)];

    public static byte[] Enter(int x, int y, int number, int modifiers) =>
        [.. Text("CINN"), .. Short(x), .. Short(y), .. Long(number), .. Short(modifiers)];

    public static byte[] KeyDown(ushort id, int modifiers, ushort place) => Key("DKDN", id, modifiers, place);
    public static byte[] KeyUp(ushort id, int modifiers, ushort place) => Key("DKUP", id, modifiers, place);

    /// <param name="minor">The receiver's version. From 1.8 on it also reads a language, which may be empty.</param>
    public static byte[] KeyRepeat(ushort id, int modifiers, ushort place, int minor) =>
        [.. Text("DKRP"), .. Short(id), .. Short(modifiers), .. Short(1), .. Short(place), .. minor >= MinorWithLanguage ? Long(0) : []];

    public static byte[] Button(int button, bool down) => [.. Text(down ? "DMDN" : "DMUP"), (byte)button];
    public static byte[] Move(int x, int y) => [.. Text("DMMV"), .. Short(x), .. Short(y)];
    public static byte[] Wheel(int x, int y) => [.. Text("DMWM"), .. Short(x), .. Short(y)];

    /// <summary>The name and version in a receiver's greeting, or null when it is not one.</summary>
    public static (string Name, int Minor)? NameIn(ReadOnlySpan<byte> message)
    {
        // Synergy and Barrier differ only in this word, and both have seven letters.
        if (message.Length < 15 || (!Starts(message, Hello) && !Starts(message, "Synergy")) ||
            BinaryPrimitives.ReadInt16BigEndian(message[7..]) != Major)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadUInt32BigEndian(message[11..]);
        return length is > 0 and <= 255 && length <= message.Length - 15
            ? (Encoding.UTF8.GetString(message.Slice(15, (int)length)), BinaryPrimitives.ReadInt16BigEndian(message[9..])) : null;
    }

    /// <summary>The receiver's screen, or null when this is another message.</summary>
    public static (int X, int Y, int Width, int Height)? SizeIn(ReadOnlySpan<byte> message)
    {
        if (message.Length < 12 || !Starts(message, "DINF"))
        {
            return null;
        }

        var (width, height) = (BinaryPrimitives.ReadInt16BigEndian(message[8..]), BinaryPrimitives.ReadInt16BigEndian(message[10..]));
        return width > 0 && height > 0
            ? (BinaryPrimitives.ReadInt16BigEndian(message[4..]), BinaryPrimitives.ReadInt16BigEndian(message[6..]), width, height)
            : null;
    }

    public static byte[] Framed(byte[] message) => [.. Long(message.Length), .. message];

    private static bool Starts(ReadOnlySpan<byte> message, string word) => message.StartsWith(Encoding.ASCII.GetBytes(word));
    private static byte[] Key(string word, ushort id, int modifiers, ushort place) =>
        [.. Text(word), .. Short(id), .. Short(modifiers), .. Short(place)];
    private static byte[] Text(string word) => Encoding.ASCII.GetBytes(word);
    private static byte[] Short(int value) => [(byte)(value >> 8), (byte)value];
    private static byte[] Long(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
}
