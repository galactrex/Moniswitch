// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using Avalonia.Input;

namespace Moniswitch.App;

/// <summary>
/// A drop-down that only changes when a line in it is chosen. A choice here is
/// saved at once, so scrolling past or an arrow key must not make one.
/// </summary>
public sealed class ChoiceBox : ComboBox
{
    public ChoiceBox() => IsTextSearchEnabled = false;

    protected override Type StyleKeyOverride => typeof(ComboBox);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs args)
    {
        if (IsDropDownOpen)
        {
            base.OnPointerWheelChanged(args);
        }
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        if (!IsDropDownOpen && args.KeyModifiers == KeyModifiers.None &&
            args.Key is (Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End))
        {
            IsDropDownOpen = args.Key is Key.Up or Key.Down;
            args.Handled = true;
            return;
        }

        base.OnKeyDown(args);
    }
}
