// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;

namespace Moniswitch.Core;

/// <summary>Chooses the main monitor: the one the shortcut and the keyboard belong to.</summary>
public static class MainMonitor
{
    public static bool CanSwitch(MonitorSnapshot monitor) => monitor.DdcAvailable && monitor.Inputs.Count >= 2;

    public static MonitorSnapshot? Select(
        IEnumerable<MonitorSnapshot> connected, string? preferredId, Rectangle? primaryBounds)
    {
        var monitors = connected.Where(CanSwitch).ToArray();
        if (!string.IsNullOrEmpty(preferredId))
        {
            // The chosen monitor may only be asleep or unplugged. Falling back
            // would move the shortcut and overwrite its saved inputs.
            return monitors.FirstOrDefault(item => item.Id == preferredId);
        }

        return monitors.FirstOrDefault(item => primaryBounds is { } bounds && item.Bounds.IntersectsWith(bounds))
            ?? monitors.FirstOrDefault();
    }

    /// <returns>True when something was filled in and the settings need saving.</returns>
    public static bool FillDefaults(
        AppSettings settings, IEnumerable<MonitorSnapshot> connected, Rectangle? primaryBounds)
    {
        if (Select(connected, settings.QuickToggleMonitorId, primaryBounds) is not { } monitor)
        {
            return false;
        }

        var saved = settings.QuickToggleMonitorId == monitor.Id;
        if (saved && settings.QuickToggleInputA is { } a && settings.QuickToggleInputB is { } b && a != b)
        {
            // Monitors sometimes leave an input out of their list. The person's
            // choice worked before, so the list does not get to replace it.
            return false;
        }

        var inputA = (saved ? settings.QuickToggleInputA : null) ?? monitor.CurrentInput ?? monitor.Inputs[0].Code;
        settings.QuickToggleMonitorId = monitor.Id;
        settings.QuickToggleInputA = inputA;
        settings.QuickToggleInputB = InputSourceCatalog.AlternativeTo(monitor.Inputs, inputA);
        return true;
    }
}
