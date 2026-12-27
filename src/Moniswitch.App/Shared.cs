// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Moniswitch.Core;
using Keys = Moniswitch.Core.Keys;
using Key = Avalonia.Input.Key;
using KeyModifiers = Avalonia.Input.KeyModifiers;

namespace Moniswitch.App;

/// <summary>Small things more than one window needs.</summary>
internal static class Shared
{
    /// <summary>The monitor a window is on. Whoever reads it there is looking at this computer.</summary>
    public static string? MonitorUnder(Window? window, DeskController desk) =>
        window?.Screens.ScreenFromWindow(window)?.Bounds is { } bounds
            ? desk.Screens.FirstOrDefault(item =>
                item.Bounds.X == bounds.X && item.Bounds.Y == bounds.Y &&
                item.Bounds.Width == bounds.Width && item.Bounds.Height == bounds.Height)?.Id
            : null;

    public static void Hide(bool hidden, params TextBox[] boxes)
    {
        foreach (var box in boxes)
        {
            box.PasswordChar = hidden ? '•' : default;
        }
    }

    /// <summary>Replaces the items only when they differ, because that closes an open list.</summary>
    public static void Fill<T>(ComboBox box, IReadOnlyList<T> items, Func<T, bool> selected)
    {
        if (box.ItemsSource is not IReadOnlyList<T> old || !old.SequenceEqual(items))
        {
            box.ItemsSource = items;
        }

        var index = items.ToList().FindIndex(item => selected(item));
        if (box.SelectedIndex != index)
        {
            box.SelectedIndex = index;
        }
    }

    public static void SetText(TextBox box, string text)
    {
        if (!box.IsKeyboardFocusWithin && box.Text != text)
        {
            box.Text = text;
        }
    }

    public static async Task PickAsync(TextBox box, string title, FilePickerFileType? type = null)
    {
        if (TopLevel.GetTopLevel(box) is { } top)
        {
            var picked = await top.StorageProvider.OpenFilePickerAsync(
                new FilePickerOpenOptions { Title = title, FileTypeFilter = type is null ? null : [type] });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
            {
                box.Text = path;
            }
        }
    }

    public static bool IsModifier(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    /// <summary>The same key press as Windows numbers it, which is how settings.json stores it.</summary>
    public static Keys ToKeys(Key key, KeyModifiers modifiers)
    {
        var code = key switch
        {
            >= Key.A and <= Key.Z => Keys.A + (key - Key.A),
            >= Key.D0 and <= Key.D9 => Keys.D0 + (key - Key.D0),
            >= Key.F1 and <= Key.F24 => Keys.F1 + (key - Key.F1),
            Key.Back => Keys.Back,
            Key.Tab => Keys.Tab,
            Key.Enter => Keys.Enter,
            Key.Escape => Keys.Escape,
            Key.Space => Keys.Space,
            Key.PageUp => Keys.PageUp,
            Key.PageDown => Keys.PageDown,
            Key.End => Keys.End,
            Key.Home => Keys.Home,
            Key.Left => Keys.Left,
            Key.Up => Keys.Up,
            Key.Right => Keys.Right,
            Key.Down => Keys.Down,
            Key.Insert => Keys.Insert,
            Key.Delete => Keys.Delete,
            Key.OemSemicolon => Keys.OemSemicolon,
            Key.OemPlus => Keys.Oemplus,
            Key.OemComma => Keys.Oemcomma,
            Key.OemMinus => Keys.OemMinus,
            Key.OemPeriod => Keys.OemPeriod,
            Key.OemQuestion => Keys.OemQuestion,
            Key.OemTilde => Keys.Oemtilde,
            Key.OemOpenBrackets => Keys.OemOpenBrackets,
            Key.OemPipe => Keys.OemPipe,
            Key.OemCloseBrackets => Keys.OemCloseBrackets,
            Key.OemQuotes => Keys.OemQuotes,
            _ => Keys.None
        };
        return code |
            (modifiers.HasFlag(KeyModifiers.Control) ? Keys.Control : 0) |
            (modifiers.HasFlag(KeyModifiers.Alt) ? Keys.Alt : 0) |
            (modifiers.HasFlag(KeyModifiers.Shift) ? Keys.Shift : 0);
    }

    /// <summary>The shortcut as keycaps. Keeps them when nothing changed.</summary>
    public static void ShowKeys(Panel panel, HotkeyBinding binding)
    {
        var keys = binding.DisplayText.Split(" + ");
        if (keys.SequenceEqual(panel.Children.Select(item => item.Tag as string)))
        {
            return;
        }

        panel.Children.Clear();
        foreach (var key in keys)
        {
            panel.Children.Add(new Border { Classes = { "key" }, Tag = key, Child = new TextBlock { Text = key } });
        }
    }
}

/// <summary>A page of Settings. It follows the desk while it is on screen.</summary>
public abstract class SettingsPage : UserControl
{
    protected SettingsPage(SettingsController settings)
    {
        Settings = settings;
        FontSize = 15;
    }

    protected SettingsController Settings { get; }
    protected DeskController Desk => Settings.Desk;
    protected AppSettings Current => Desk.Store.Current;

    /// <summary>True while this page fills its own controls, which must not count as a choice.</summary>
    protected bool IsRendering { get; private set; }

    protected abstract void Render();

    protected void Refresh()
    {
        IsRendering = true;
        try
        {
            Render();
        }
        finally
        {
            IsRendering = false;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        Desk.Changed += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        Desk.Changed -= Refresh;
        base.OnDetachedFromVisualTree(args);
    }
}
