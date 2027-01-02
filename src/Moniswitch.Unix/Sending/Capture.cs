// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Unix.Sending;

/// <summary>Something the keyboard or mouse did while this computer holds them for the other one.</summary>
public abstract record Captured;

public enum KeyMove
{
    Down,
    Up,
    Repeat
}

/// <param name="Code">The key's place on the keyboard, as Linux numbers it.</param>
/// <param name="Symbol">What the key means right now, as an X11 keysym.</param>
/// <param name="Character">The character it types, or 0.</param>
/// <param name="Plain">The keysym without Shift or AltGr, which is how a shortcut names a key.</param>
/// <param name="Locks">The lock keys that are on, as <see cref="KeyNames"/> masks.</param>
public sealed record CapturedKey(KeyMove Move, int Code, uint Symbol, uint Character, uint Plain, int Locks = 0) : Captured
{
    // A record would print every member, and nothing may ever write down what someone types.
    public override string ToString() => nameof(CapturedKey);
}

public sealed record CapturedMotion(double X, double Y) : Captured;

/// <param name="Button">1 left, 2 middle, 3 right, 4 back, 5 forward.</param>
public sealed record CapturedButton(int Button, bool Down) : Captured;

/// <summary>One notch is 120. Up and right are positive.</summary>
public sealed record CapturedWheel(int X, int Y) : Captured;

/// <summary>Holds this computer's keyboard and mouse, so that nothing here reacts to them.</summary>
public interface ICapture : IDisposable
{
    /// <summary>Looks why this desktop cannot do it, or returns null when it can.</summary>
    string? FindProblem();

    /// <summary>Raised on any thread, in order.</summary>
    event Action<Captured>? Heard;

    /// <summary>The desktop took the keyboard back, for a lock screen for example.</summary>
    event Action? Lost;

    /// <summary>Returns when the keyboard is really held, and throws when that does not happen.</summary>
    Task HoldAsync();

    Task ReleaseAsync();
}
