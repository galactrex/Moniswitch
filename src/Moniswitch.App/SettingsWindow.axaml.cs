// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Moniswitch.Core;

namespace Moniswitch.App;

public enum SettingsSection
{
    General,
    Keyboard,
    Routes,
    Canvas
}

public sealed partial class SettingsWindow : Window
{
    private readonly SettingsPage[] _pages;

    public SettingsWindow(SettingsController settings, ILanCanvas? canvas)
    {
        InitializeComponent();
        // Kept for as long as the window is open, so half a form survives a look at another page.
        _pages = [new GeneralPage(settings), new KeyboardPage(settings), new RoutesPage(settings)];
        if (canvas is not null)
        {
            _pages = [.. _pages, new CanvasPage(settings, canvas)];
        }
        else
        {
            Sections.Items.RemoveAt((int)SettingsSection.Canvas);
        }

        Sections.SelectionChanged += (_, _) => ShowPage();
        ShowPage();
    }

    public void Show(SettingsSection section)
    {
        Sections.SelectedIndex = (int)section;
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args is { Handled: false, Key: Key.Escape })
        {
            Close();
        }
    }

    private void ShowPage()
    {
        Page.Content = _pages[Math.Max(0, Sections.SelectedIndex)];
        Scroller.Offset = default;
    }
}
