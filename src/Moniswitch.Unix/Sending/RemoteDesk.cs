// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Core;

namespace Moniswitch.Unix.Sending;

/// <summary>Turns what the keyboard and mouse do here into messages for one receiver. Not safe for two threads at once.</summary>
/// <param name="swapsCommand">Ctrl arrives as Command and the other way round, so that copying feels the same between a PC and a Mac.</param>
public sealed class RemoteDesk(Action<byte[]> send, Func<HotkeyBinding> shortcut, (int X, int Y, int Width, int Height) screen, int minor,
    bool swapsCommand = false)
{
    // By code, because the meaning of a key can change before it is let go.
    private readonly Dictionary<int, (ushort Id, int Modifier)> _keys = [];
    private readonly HashSet<int> _buttons = [];
    private int _shortcutKey;
    private int _number;
    private double _x = screen.X + screen.Width / 2.0;
    private double _y = screen.Y + screen.Height / 2.0;

    /// <summary>True when no key is down on the other computer and the shortcut's own key is up.</summary>
    public bool IsQuiet => _keys.Count == 0 && _shortcutKey == 0;

    public void Enter() => send(Wire.Enter((int)_x, (int)_y, ++_number, 0));

    /// <summary>Lets go of everything first. A key left down would repeat there until someone presses it again.</summary>
    public void Leave()
    {
        foreach (var (code, key) in _keys.ToArray())
        {
            _keys.Remove(code);
            send(Wire.KeyUp(key.Id, Modifiers, KeyNames.Place(code)));
        }

        foreach (var button in _buttons)
        {
            send(Wire.Button(button, down: false));
        }

        _buttons.Clear();
        _shortcutKey = 0;
        send(Wire.Leave);
    }

    /// <returns>True when this completed the shortcut, which is not passed on.</returns>
    public bool Handle(Captured item)
    {
        switch (item)
        {
            case CapturedKey key:
                return HandleKey(key);
            case CapturedMotion motion:
                _x = Math.Clamp(_x + motion.X, screen.X, screen.X + screen.Width - 1);
                _y = Math.Clamp(_y + motion.Y, screen.Y, screen.Y + screen.Height - 1);
                send(Wire.Move((int)_x, (int)_y));
                break;
            // A button that was already down when the keyboard left is not theirs to let go.
            case CapturedButton button when button.Down ? _buttons.Add(button.Button) : _buttons.Remove(button.Button):
                send(Wire.Button(button.Button, button.Down));
                break;
            case CapturedWheel wheel:
                send(Wire.Wheel(wheel.X, wheel.Y));
                break;
        }

        return false;
    }

    /// <summary>The modifiers held here, which is what the shortcut means.</summary>
    private int Held => _keys.Values.Aggregate(0, (all, key) => all | key.Modifier);

    /// <summary>The modifiers as the other computer should see them.</summary>
    private int Modifiers => !swapsCommand ? Held
        : (Held & ~(KeyNames.Control | KeyNames.Super))
          | ((Held & KeyNames.Control) != 0 ? KeyNames.Super : 0)
          | ((Held & KeyNames.Super) != 0 ? KeyNames.Control : 0);

    private uint Swapped(uint symbol) => !swapsCommand ? symbol : symbol switch
    {
        0xFFE3 or 0xFFE4 => symbol + 8,
        0xFFEB or 0xFFEC => symbol - 8,
        _ => symbol
    };

    private bool HandleKey(CapturedKey key)
    {
        if (key.Code == _shortcutKey)
        {
            _shortcutKey = key.Move == KeyMove.Up ? 0 : _shortcutKey;
            return false;
        }

        var place = KeyNames.Place(key.Code);
        if (key.Move == KeyMove.Up)
        {
            // The shortcut that brought us here can still be held, and its keys were never sent.
            if (_keys.Remove(key.Code, out var held))
            {
                send(Wire.KeyUp(held.Id, Modifiers | key.Locks, place));
            }

            return false;
        }

        if (key.Move == KeyMove.Repeat)
        {
            if (_keys.TryGetValue(key.Code, out var held) && held.Modifier == 0)
            {
                send(Wire.KeyRepeat(held.Id, Modifiers | key.Locks, place, minor));
            }

            return false;
        }

        if (KeyNames.Matches(shortcut(), key.Plain, key.Code, Held))
        {
            _shortcutKey = key.Code;
            return true;
        }

        if (KeyNames.Id(Swapped(key.Symbol), key.Character) is not 0 and var id)
        {
            send(Wire.KeyDown(id, Modifiers | key.Locks, place));
            _keys[key.Code] = (id, KeyNames.ModifierOf(key.Symbol));
        }

        return false;
    }
}
