// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;

namespace Moniswitch.Core;

/// <summary>One cable of a monitor, and the computer on it when that is known.</summary>
public sealed record Choice(byte Input, string InputName, Computer? Computer, bool IsCurrent);

/// <summary>One monitor as the window shows it.</summary>
public sealed record ScreenModel(
    string Id, string Name, Rectangle Bounds, bool Answers, bool IsMain, IReadOnlyList<Choice> Choices)
{
    public Choice? Current => Choices.FirstOrDefault(item => item.IsCurrent);
}

public static class DeskModel
{
    public static IReadOnlyList<ScreenModel> Build(IReadOnlyList<MonitorSnapshot> monitors, AppSettings settings) =>
        monitors.Select((monitor, index) => new ScreenModel(
            monitor.Id,
            NameOf(monitor, index, settings.PrivacyView),
            monitor.Bounds,
            monitor.DdcAvailable && monitor.Inputs.Count > 0,
            monitor.Id == settings.QuickToggleMonitorId,
            Choices(monitor, settings))).ToArray();

    private static string NameOf(MonitorSnapshot monitor, int index, bool isPrivate) =>
        isPrivate || string.IsNullOrWhiteSpace(monitor.Name)
            ? $"Display {(monitor.DisplayNumber == int.MaxValue ? index + 1 : monitor.DisplayNumber)}"
            : monitor.Name;

    private static Choice[] Choices(MonitorSnapshot monitor, AppSettings settings)
    {
        // Monitors leave inputs out of their list. One that shows a picture now,
        // or that someone matched to a computer, exists all the same.
        var inputs = monitor.Inputs.Select(item => item.Code)
            .Concat(settings.InputOwners.Where(item => item.MonitorId == monitor.Id).Select(item => item.Input))
            .Concat(monitor.CurrentInput is { } current ? [current] : [])
            .Distinct();
        return inputs
            .Select(input => new Choice(
                input,
                monitor.Inputs.FirstOrDefault(item => item.Code == input)?.Name ?? InputSourceCatalog.NameOf(input),
                settings.OwnerOf(monitor.Id, input),
                monitor.CurrentInput == input))
            .OrderBy(item => item.Computer switch { { IsThis: true } => 0, null => 2, _ => 1 })
            .ToArray();
    }
}
