// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using Moniswitch.Core;
using Moniswitch.Core.Tests;
using Moniswitch.Windows;

if (args.Contains("--scan"))
{
    // Reads this computer's monitors. Switches nothing.
    using var service = new MonitorService();
    await service.RefreshAsync();
    foreach (var item in service.Monitors)
    {
        Console.WriteLine($"{item.Name} {item.Bounds} answers={item.DdcAvailable} now={item.CurrentInput} " +
                          $"inputs={string.Join(",", item.Inputs.Select(input => input.Name))}");
    }

    Console.WriteLine($"primary={service.PrimaryBounds} wallpaper={Wallpaper.TryGetPath() is not null}");
    return 0;
}

return await Checks.RunAsync(
    [.. SettingsTests.All, .. LayoutTests.All, .. CoordinatorTests.All, .. DeskModelTests.All, .. DeskControllerTests.All, .. SettingsControllerTests.All,
     .. OperatingSystem.IsWindows() ? [.. LanCanvasTests.All, .. WindowsTests.All] : Array.Empty<Check>()]);
