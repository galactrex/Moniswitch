// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using Moniswitch.Core;

namespace Moniswitch.Windows;

internal sealed class PhysicalMonitorSet : IDisposable
{
    private PhysicalMonitorSet()
    {
    }

    public List<MonitorDevice> Devices { get; } = [];

    public static PhysicalMonitorSet OpenAll()
    {
        var result = new PhysicalMonitorSet();
        var windowsDisplayNumbers = NativeMethods.GetWindowsDisplayNumbers();
        NativeMethods.MonitorEnumProc callback = (logicalHandle, _, _, _) =>
        {
            var info = new NativeMethods.MonitorInfoEx
            {
                Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>()
            };

            if (!NativeMethods.GetMonitorInfo(logicalHandle, ref info) ||
                !NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(logicalHandle, out var count))
            {
                return true;
            }

            var physical = new NativeMethods.PhysicalMonitor[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(logicalHandle, count, physical))
            {
                return true;
            }

            var hardwareId = NativeMethods.GetMonitorHardwareId(info.DeviceName);
            var displayNumber = windowsDisplayNumbers.TryGetValue(info.DeviceName, out var mappedNumber)
                ? mappedNumber
                : DisplayIdentity.NumberOf(info.DeviceName);
            var bounds = Rectangle.FromLTRB(
                info.MonitorLeft,
                info.MonitorTop,
                info.MonitorRight,
                info.MonitorBottom);

            foreach (var (index, item) in physical.Index())
            {
                // Mirrored monitors share one id. Each needs its own, or a click
                // on the second would switch the first.
                result.Devices.Add(new MonitorDevice(
                    item.Handle,
                    info.DeviceName,
                    item.Description,
                    index == 0 || hardwareId.Length == 0 ? hardwareId : $"{hardwareId}+{index + 1}",
                    displayNumber,
                    bounds));
            }

            return true;
        };

        if (!NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
        {
            result.Dispose();
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate monitors.");
        }

        GC.KeepAlive(callback);

        // Capability requests can be slow. Separate monitors sit on separate DDC
        // channels, so loading them concurrently keeps startup responsive.
        Parallel.ForEach(result.Devices, device => device.LoadMetadata());
        return result;
    }

    public void Dispose()
    {
        foreach (var device in Devices)
        {
            device.Dispose();
        }

        // Devices stays populated: the UI thread may still be enumerating this
        // set while a scan on another thread replaces it.
    }
}

internal sealed class MonitorDevice : IDisposable
{
    private const byte InputSourceVcpCode = 0x60;

    public MonitorDevice(
        IntPtr handle,
        string displayName,
        string description,
        string hardwareId,
        int displayNumber,
        Rectangle bounds)
    {
        Handle = handle;
        DisplayName = displayName;
        Description = description;
        HardwareId = hardwareId;
        DisplayNumber = displayNumber;
        Bounds = bounds;
        ProductCode = MonitorCapabilities.GetProductCode(hardwareId);
        Id = string.IsNullOrWhiteSpace(hardwareId)
            ? $"{displayName}:{description}"
            : hardwareId;
        Name = MonitorCapabilities.IsGenericDescription(description)
            ? ProductCode
            : description;
    }

    public IntPtr Handle { get; }
    public string Id { get; }
    public string Name { get; private set; }
    public string DisplayName { get; }
    public string Description { get; }
    public string ProductCode { get; }
    public string HardwareId { get; }
    public int DisplayNumber { get; }
    public Rectangle Bounds { get; }
    public List<InputSource> Inputs { get; } = [];
    public byte? CurrentInput { get; set; }
    public bool DdcAvailable { get; private set; }

    public void LoadMetadata()
    {
        try
        {
            var capabilities = NativeMethods.TryReadCapabilities(Handle);
            var model = MonitorCapabilities.ExtractModel(capabilities);
            if (!string.IsNullOrWhiteSpace(model))
            {
                Name = model;
            }

            foreach (var code in MonitorCapabilities.ExtractInputCodes(capabilities))
            {
                Inputs.Add(new InputSource(code, InputSourceCatalog.NameOf(code)));
            }
        }
        catch
        {
            // A monitor may implement input switching without exposing a valid
            // MCCS capabilities string. Current-input probing below still works.
        }

        if (TryReadCurrentInput(out var current))
        {
            CurrentInput = current;
            DdcAvailable = true;
            if (Inputs.All(item => item.Code != current))
            {
                Inputs.Add(new InputSource(current, InputSourceCatalog.NameOf(current)));
            }
        }

        Inputs.Sort((left, right) => left.Code.CompareTo(right.Code));
    }

    public bool TryReadCurrentInput(out byte input)
    {
        input = 0;
        if (!NativeMethods.GetVCPFeatureAndVCPFeatureReply(
                Handle,
                InputSourceVcpCode,
                out _,
                out var current,
                out _))
        {
            return false;
        }

        input = InputSourceCatalog.DecodeValue(current);
        return true;
    }

    public MonitorSnapshot Snapshot() => new(
        Id,
        Name,
        DisplayName,
        ProductCode,
        HardwareId,
        DisplayNumber,
        Bounds,
        Inputs.ToArray(),
        CurrentInput,
        DdcAvailable);

    public void Dispose() => NativeMethods.DestroyPhysicalMonitor(Handle);
}
