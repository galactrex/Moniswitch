// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Core;

/// <summary>
/// Turns observed key transitions into one shortcut press, reported only after
/// every key of the shortcut has been released.
/// </summary>
public sealed class ShortcutTracker(HotkeyBinding binding)
{
    private const long RepeatGuardMilliseconds = 600;
    private bool _controlDown;
    private bool _altDown;
    private bool _shiftDown;
    private bool _bindingKeyDown;
    private bool _pending;
    private long? _lastPress;

    public bool AnyDown => _controlDown || _altDown || _shiftDown || _bindingKeyDown;

    /// <param name="isKeyDown">
    /// Reads the current key state, or null while that state is unreliable
    /// because Deskflow is consuming keys for the other computer.
    /// </param>
    /// <returns>True when the complete shortcut was pressed and released.</returns>
    public bool Observe(Keys key, bool isDown, long now, Func<Keys, bool>? isKeyDown)
    {
        if (key is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey)
        {
            _controlDown = isDown;
        }
        else if (key is Keys.Menu or Keys.LMenu or Keys.RMenu)
        {
            _altDown = isDown;
        }
        else if (key is Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey)
        {
            _shiftDown = isDown;
        }
        else if (key == binding.Key)
        {
            _bindingKeyDown = isDown;
            if (isDown)
            {
                ReleaseStaleModifiers(isKeyDown);
                if (_controlDown == binding.Control &&
                    _altDown == binding.Alt &&
                    _shiftDown == binding.Shift &&
                    (_lastPress is not { } last || now - last >= RepeatGuardMilliseconds))
                {
                    _lastPress = now;
                    _pending = true;
                }
            }
        }

        if (!_pending || AnyDown)
        {
            return false;
        }

        _pending = false;
        return true;
    }

    /// <summary>
    /// Forgets keys whose release was never observed. Windows hides key-ups on
    /// the secure desktop (Ctrl+Alt+Del, UAC) from the keyboard hook.
    /// </summary>
    public void ReleaseStaleKeys(Func<Keys, bool>? isKeyDown)
    {
        ReleaseStaleModifiers(isKeyDown);
        if (isKeyDown is not null)
        {
            _bindingKeyDown &= isKeyDown(binding.Key);
        }
    }

    private void ReleaseStaleModifiers(Func<Keys, bool>? isKeyDown)
    {
        if (isKeyDown is null)
        {
            return;
        }

        _controlDown &= isKeyDown(Keys.ControlKey);
        _altDown &= isKeyDown(Keys.Menu);
        _shiftDown &= isKeyDown(Keys.ShiftKey);
    }
}
