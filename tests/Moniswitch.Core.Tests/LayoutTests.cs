// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class LayoutTests
{
    private static readonly Rectangle Wide = new(0, 0, 1920, 1080);

    public static IReadOnlyList<Check> All =>
    [
        new("a portrait screen, then two wide ones", () =>
            Fits(new Rectangle(-1080, -400, 1080, 1920), Wide, new Rectangle(1920, 0, 2560, 1440))),
        new("one above the other", () => Fits(Wide, new Rectangle(200, 1080, 1920, 1080))),
        new("two by two", () => Fits(Wide, new Rectangle(1920, 0, 1920, 1080),
            new Rectangle(0, 1080, 1920, 1080), new Rectangle(1920, 1080, 1920, 1080))),
        new("mirrored screens both get a place", () => Fits(Wide, Wide, new Rectangle(1920, 0, 1920, 1080))),
        new("a screen without a size", () => Fits(Wide, new Rectangle(1920, 0, 0, 0))),
        new("no screens", () => Equal(0, DeskLayout.Arrange([], 800, 400, 20, 30).Count)),
        new("order is kept", () =>
        {
            var desk = DeskLayout.Arrange([new Rectangle(1920, 0, 1920, 1080), Wide], 800, 400, 20, 30);
            True(desk[1].X < desk[0].X, "left and right were swapped");
        })
    ];

    private static void Fits(params Rectangle[] monitors)
    {
        const double width = 1100, height = 520, gap = 18, caption = 34;
        var desk = DeskLayout.Arrange(monitors, width, height, gap, caption);
        Equal(monitors.Length, desk.Count);
        for (var index = 0; index < desk.Count; index++)
        {
            var item = desk[index];
            True(item.X >= -0.01 && item.Y >= -0.01 && item.X + item.Width <= width + 0.01 &&
                 item.Y + item.Height + caption <= height + 0.01, $"screen {index} leaves the window: {item}");
            if (monitors[index].Width > 0)
            {
                True(Math.Abs(item.Width / item.Height - (double)monitors[index].Width / monitors[index].Height) < 0.01,
                    $"screen {index} is stretched");
            }

            foreach (var other in desk.Skip(index + 1))
            {
                var apart = item.X + item.Width + gap <= other.X + 0.01 || other.X + other.Width + gap <= item.X + 0.01 ||
                            item.Y + item.Height + caption + gap <= other.Y + 0.01 ||
                            other.Y + other.Height + caption + gap <= item.Y + 0.01;
                True(apart, $"{item} touches {other}");
            }
        }
    }
}
