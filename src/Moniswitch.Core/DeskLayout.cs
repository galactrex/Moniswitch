// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;

namespace Moniswitch.Core;

public readonly record struct DeskRect(double X, double Y, double Width, double Height);

/// <summary>Fits the monitors into the window in their own arrangement and proportions.</summary>
public static class DeskLayout
{
    public static IReadOnlyList<DeskRect> Arrange(
        IReadOnlyList<Rectangle> monitors, double width, double height, double gap, double caption)
    {
        if (monitors.Count == 0)
        {
            return [];
        }

        var placed = SeparateOverlaps(monitors);
        // Every gap and caption takes a fixed space, so count them before scaling.
        var columns = Steps(placed, (before, after) => before.Right <= after.Left);
        var rows = Steps(placed, (before, after) => before.Bottom <= after.Top);
        var left = placed.Min(item => item.Left);
        var top = placed.Min(item => item.Top);
        var roomWide = Math.Max(1, width - columns.Max() * gap);
        var roomHigh = Math.Max(1, height - rows.Max() * (gap + caption) - caption);
        var scale = Math.Min(
            roomWide / (placed.Max(item => item.Right) - left),
            roomHigh / (placed.Max(item => item.Bottom) - top));

        var result = placed.Select((item, index) => new DeskRect(
            (item.Left - left) * scale + columns[index] * gap,
            (item.Top - top) * scale + rows[index] * (gap + caption),
            item.Width * scale,
            item.Height * scale)).ToArray();
        var shiftX = (width - result.Max(item => item.X + item.Width)) / 2;
        var shiftY = (height - result.Max(item => item.Y + item.Height + caption)) / 2;
        return result.Select(item => item with { X = item.X + shiftX, Y = item.Y + shiftY }).ToArray();
    }

    // Mirrored monitors report the same position. Both still need a place.
    private static Rectangle[] SeparateOverlaps(IReadOnlyList<Rectangle> monitors)
    {
        var placed = new List<Rectangle>();
        foreach (var monitor in monitors)
        {
            var item = monitor.Width > 0 && monitor.Height > 0 ? monitor : new Rectangle(monitor.Location, new Size(1920, 1080));
            if (placed.Any(other => other.IntersectsWith(item)))
            {
                item.X = placed.Max(other => other.Right);
            }

            placed.Add(item);
        }

        return [.. placed];
    }

    private static int[] Steps(Rectangle[] items, Func<Rectangle, Rectangle, bool> isBefore)
    {
        var steps = new int[items.Length];
        // The longest chain cannot be longer than the number of monitors.
        for (var pass = 0; pass < items.Length; pass++)
        {
            for (var index = 0; index < items.Length; index++)
            {
                for (var other = 0; other < items.Length; other++)
                {
                    if (isBefore(items[other], items[index]))
                    {
                        steps[index] = Math.Max(steps[index], steps[other] + 1);
                    }
                }
            }
        }

        return steps;
    }
}
