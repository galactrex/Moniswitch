// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using System.Drawing;
using Moniswitch.Core;

namespace Moniswitch.Windows;

public sealed class MonitorService : IMonitorControl, IDisposable
{
    private const byte InputSourceVcpCode = 0x60;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private PhysicalMonitorSet? _monitorSet;

    public IReadOnlyList<MonitorSnapshot> Monitors =>
        _monitorSet?.Devices.Select(device => device.Snapshot()).ToArray() ?? [];

    public Rectangle? PrimaryBounds => NativeMethods.GetPrimaryBounds();

    public Task RefreshAsync() => LockedAsync(() =>
    {
        var replacement = PhysicalMonitorSet.OpenAll();
        Interlocked.Exchange(ref _monitorSet, replacement)?.Dispose();
        return true;
    });

    public Task<byte?> ReadCurrentInputAsync(string monitorId) => LockedAsync(() =>
    {
        var device = Find(monitorId);
        if (device is not null && device.TryReadCurrentInput(out var current))
        {
            device.CurrentInput = current;
        }

        // The last known input stays when the monitor does not answer.
        return device?.CurrentInput;
    });

    public Task<bool> SwitchAsync(string monitorId, byte input) => LockedAsync(() => Switch(monitorId, input));

    private MonitorDevice? Find(string monitorId) =>
        _monitorSet?.Devices.FirstOrDefault(item => item.Id == monitorId);

    private async Task<T> LockedAsync<T>(Func<T> work)
    {
        await _commandLock.WaitAsync();
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private bool Switch(string monitorId, byte input)
    {
        var device = Find(monitorId)
            ?? throw new InvalidOperationException("That monitor is no longer connected. Scan again and retry.");

        byte? lastReportedInput = null;
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            if (NativeMethods.SetVCPFeature(device.Handle, InputSourceVcpCode, input))
            {
                Thread.Sleep(350);
                if (!device.TryReadCurrentInput(out var reportedInput))
                {
                    // Some monitors stop answering on an inactive input. A
                    // retained handle still lets us send the way back.
                    device.CurrentInput = input;
                    return false;
                }

                device.CurrentInput = reportedInput;
                lastReportedInput = reportedInput;
                if (reportedInput == input)
                {
                    return true;
                }
            }

            Thread.Sleep(200);
        }

        var requested = InputSourceCatalog.NameOf(input);
        throw new Win32Exception(lastReportedInput is { } actual
            ? $"{device.Name} stayed on {InputSourceCatalog.NameOf(actual)} instead of switching to {requested}."
            : $"{device.Name} did not accept the switch to {requested}.");
    }

    public void Dispose()
    {
        _monitorSet?.Dispose();
        _commandLock.Dispose();
    }
}
