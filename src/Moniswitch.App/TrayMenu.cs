// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using Moniswitch.Core;

namespace Moniswitch.App;

internal sealed record TrayActions(Action Open, Action<SettingsSection> Settings, Action Exit);

/// <param name="Text">Null draws a line between groups.</param>
internal sealed record TrayEntry(
    string? Text, Action? Run = null, bool IsEnabled = true, bool IsChecked = false, IReadOnlyList<TrayEntry>? Items = null);

/// <summary>The menu on a right click. It can do everything the panel can, without a window.</summary>
internal static class TrayMenu
{
    private static readonly TrayEntry Line = new(null);

    public static IReadOnlyList<TrayEntry> Build(DeskController desk, ILanCanvas? canvas, TrayActions actions)
    {
        var settings = desk.Store.Current;
        var idle = !desk.IsSwitching && !desk.IsScanning;
        var entries = new List<TrayEntry>
        {
            new("Open Moniswitch", actions.Open),
            new("Settings", () => actions.Settings(SettingsSection.General)),
            Line,
            new(desk.Features.ListensForShortcut ? $"Swap the main screen ({settings.Hotkey.ToBinding().DisplayText})" : "Swap the main screen", () => _ = desk.ToggleAsync(), idle)
        };
        if (desk.MoveAllTarget is { } target)
        {
            entries.Add(new($"Move everything to {target.InSentence}", () => _ = desk.MoveAllAsync(target.Id), idle));
        }

        var screens = desk.Screens.Where(item => item.Answers).ToArray();
        if (screens.Length > 0)
        {
            entries.Add(new("Screens", IsEnabled: idle, Items: [.. screens.Select(screen => new TrayEntry(
                screen.Name, Items: [.. screen.Choices.Select(choice => new TrayEntry(
                    choice.Computer is { } computer ? $"{computer.Name}, {choice.InputName}" : choice.InputName,
                    () => _ = desk.SwitchAsync(screen.Id, choice.Input), IsChecked: choice.IsCurrent))]))]));
            entries.Add(new("Main screen", IsEnabled: idle, Items: [.. screens.Where(item => item.Choices.Count > 1).Select(screen =>
                new TrayEntry(screen.Name, () => desk.UseAsMain(screen.Id), IsChecked: screen.IsMain))]));
        }

        if (settings.Profiles.Count > 0)
        {
            var routes = settings.Profiles.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase);
            entries.Add(new("Saved routes", IsEnabled: idle, Items: [.. routes.Select((route, index) => new TrayEntry(
                settings.PrivacyView ? $"Saved route {index + 1}" : route.Name, () => _ = desk.ApplyAsync(route)))]));
        }

        if (canvas is not null)
        {
            entries.Add(new("LAN Canvas", Items:
            [
                new(canvas.Status, IsEnabled: false),
                new("Start", () => _ = TryAsync(desk, canvas.StartAsync), !canvas.IsRunning),
                new("Stop", () => _ = TryAsync(desk, canvas.StopAsync), canvas.CanStop),
                new("LAN Canvas settings", () => actions.Settings(SettingsSection.Canvas))
            ]));
        }

        if (settings.InputSharing.Enabled)
        {
            entries.Add(Line);
            entries.Add(new(desk.KeyboardSentence, IsEnabled: false));
        }

        entries.Add(Line);
        entries.Add(new("Scan again", () => _ = desk.RefreshAsync(), idle));
        // Leaving halfway through a switch could strand the keyboard.
        entries.Add(new("Exit", actions.Exit, !desk.IsSwitching));
        return entries;
    }

    /// <summary>Everything that can be seen, to tell whether the menu changed.</summary>
    public static string Describe(IReadOnlyList<TrayEntry> entries) => string.Join('\n', entries.Select(item =>
        $"{item.Text}|{item.IsEnabled}|{item.IsChecked}{(item.Items is { } items ? $"{{{Describe(items)}}}" : "")}"));

    public static NativeMenu ToNative(IReadOnlyList<TrayEntry> entries)
    {
        var menu = new NativeMenu();
        foreach (var entry in entries)
        {
            if (entry.Text is null)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                continue;
            }

            var item = new NativeMenuItem(entry.Text) { IsEnabled = entry.IsEnabled, IsChecked = entry.IsChecked };
            if (entry.IsChecked)
            {
                item.ToggleType = MenuItemToggleType.CheckBox;
            }

            if (entry.Items is { } items)
            {
                item.Menu = ToNative(items);
            }

            item.Click += (_, _) => entry.Run?.Invoke();
            menu.Items.Add(item);
        }

        return menu;
    }

    private static async Task TryAsync(DeskController desk, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            desk.Report($"LAN Canvas: {exception.Message}");
        }
    }
}
