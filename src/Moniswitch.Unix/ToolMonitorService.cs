// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using System.Text.RegularExpressions;
using Moniswitch.Core;

namespace Moniswitch.Unix;

/// <summary>A screen as the desktop arranges it.</summary>
public sealed record ScreenPlace(string Name, Rectangle Bounds, bool IsPrimary);

/// <summary>Reads and switches monitors through a separate program.</summary>
/// <param name="screens">Called where <see cref="RefreshAsync"/> is called, before any waiting.</param>
public sealed partial class ToolMonitorService(
    IMonitorTool tool, Func<IReadOnlyList<ScreenPlace>> screens, Func<TimeSpan, Task>? wait = null) : IMonitorControl, IDisposable
{
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly Func<TimeSpan, Task> _wait = wait ?? Task.Delay;
    // Replaced as a whole, because the window reads them while a scan runs.
    private volatile IReadOnlyList<MonitorSnapshot> _monitors = [];

    public IReadOnlyList<MonitorSnapshot> Monitors => _monitors;
    public Rectangle? PrimaryBounds { get; private set; }

    public async Task RefreshAsync()
    {
        var places = screens();
        PrimaryBounds = places.FirstOrDefault(item => item.IsPrimary)?.Bounds;
        await _commandLock.WaitAsync();
        try
        {
            var found = await tool.FindAsync();
            var bounds = Place(found, places);
            _monitors = await Task.WhenAll(found.Select(async (item, index) =>
            {
                var current = await ReadAsync(item.Address);
                var inputs = item.Inputs.Concat(current is { } shown ? [shown] : []).Distinct().Order();
                return new MonitorSnapshot(
                    item.Id, item.Name, item.Connector, item.Name, item.Address, index + 1, bounds[index],
                    [.. inputs.Select(code => new InputSource(code, InputSourceCatalog.NameOf(code)))],
                    current, current is not null);
            }));
        }
        finally
        {
            _commandLock.Release();
        }
    }

    public async Task<byte?> ReadCurrentInputAsync(string monitorId)
    {
        await _commandLock.WaitAsync();
        try
        {
            if (Find(monitorId) is not { } monitor)
            {
                return null;
            }

            if (await ReadAsync(monitor.HardwareId) is not { } current)
            {
                return monitor.CurrentInput;
            }

            Show(monitorId, current);
            return current;
        }
        finally
        {
            _commandLock.Release();
        }
    }

    public async Task<bool> SwitchAsync(string monitorId, byte input)
    {
        await _commandLock.WaitAsync();
        try
        {
            return await SwitchLockedAsync(monitorId, input);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    public void Dispose() => _commandLock.Dispose();

    // The same steps and times as on Windows.
    private async Task<bool> SwitchLockedAsync(string monitorId, byte input)
    {
        var monitor = Find(monitorId)
            ?? throw new InvalidOperationException("That monitor is no longer connected. Scan again and retry.");
        byte? last = null;
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            if (await tool.SendAsync(monitor.HardwareId, input))
            {
                await _wait(TimeSpan.FromMilliseconds(350));
                last = await ReadAsync(monitor.HardwareId);
                Show(monitorId, last ?? input);
                if (last is null || last == input)
                {
                    // Some monitors stop answering a computer they no longer show.
                    return last is not null;
                }
            }

            await _wait(TimeSpan.FromMilliseconds(200));
        }

        var requested = InputSourceCatalog.NameOf(input);
        throw new InvalidOperationException(last is { } actual
            ? $"{monitor.Name} stayed on {InputSourceCatalog.NameOf(actual)} instead of switching to {requested}."
            : $"{monitor.Name} did not accept the switch to {requested}.");
    }

    private async Task<byte?> ReadAsync(string address)
    {
        try
        {
            return await tool.ReadAsync(address);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private MonitorSnapshot? Find(string monitorId) => _monitors.FirstOrDefault(item => item.Id == monitorId);

    private void Show(string monitorId, byte input) =>
        _monitors = [.. _monitors.Select(item => item.Id == monitorId ? item with { CurrentInput = input } : item)];

    private static Rectangle[] Place(IReadOnlyList<FoundMonitor> found, IReadOnlyList<ScreenPlace> places)
    {
        var free = places.ToList();
        var bounds = new Rectangle[found.Count];
        var missing = new List<int>();
        for (var index = 0; index < found.Count; index++)
        {
            // Monitors of the same model share a name on a Mac. Then the name does not say which is which.
            var name = Plain(found[index].Connector);
            if (found.Count(item => Plain(item.Connector) == name) == 1 &&
                places.Where(item => Plain(item.Name) == name).ToArray() is [var place])
            {
                bounds[index] = place.Bounds;
                free.Remove(place);
            }
            else
            {
                missing.Add(index);
            }
        }

        // One of each left over can only belong together. With more, any order would be a guess.
        if (missing is [var last] && free is [var only])
        {
            bounds[last] = only.Bounds;
        }

        return bounds;
    }

    // The kernel says HDMI-A-1 where X11 says HDMI-1.
    private static string Plain(string name) => HdmiPattern().Replace(name.Trim(), "HDMI-").ToUpperInvariant();

    [GeneratedRegex("^HDMI-[A-Z]-", RegexOptions.IgnoreCase)]
    private static partial Regex HdmiPattern();
}
