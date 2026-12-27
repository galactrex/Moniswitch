// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;

namespace Moniswitch.Core;

/// <summary>Where LAN Canvas can show the Linux desktop: one screen, or all of them as one.</summary>
/// <param name="Key">The Windows display name, or <see cref="Everything"/>.</param>
public sealed record CanvasTarget(string Key, string Name, int ScreenCount, Rectangle Bounds)
{
    public const string Everything = "all";

    public override string ToString() => Name;

    public static IReadOnlyList<CanvasTarget> From(IReadOnlyList<MonitorSnapshot> monitors, AppSettings settings)
    {
        // Mirrored monitors show one screen between them.
        var screens = monitors.Zip(DeskModel.Build(monitors, settings))
            .DistinctBy(item => item.First.DisplayName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item.First.Bounds.Left).ThenBy(item => item.First.Bounds.Top)
            .Select(item => new CanvasTarget(item.First.DisplayName, item.Second.Name, 1, item.First.Bounds))
            .ToArray();
        return screens.Length < 2
            ? screens
            : [new CanvasTarget(Everything, "All screens as one", screens.Length,
                screens.Select(item => item.Bounds).Aggregate(Rectangle.Union)), .. screens];
    }

    /// <returns>The chosen target, or null when that screen is not connected.</returns>
    public static CanvasTarget? Find(IReadOnlyList<CanvasTarget> targets, string? key) =>
        targets.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase)) ??
        // With a single screen, that screen is everything.
        (string.IsNullOrWhiteSpace(key) || key == Everything ? targets.FirstOrDefault() : null);
}
