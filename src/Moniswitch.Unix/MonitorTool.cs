// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Unix;

/// <param name="Id">Stays the same after a restart, because settings are saved under it.</param>
/// <param name="Connector">What the desktop calls this screen, as far as the tool knows.</param>
/// <param name="Address">How the tool finds this monitor right now.</param>
/// <param name="Inputs">Empty when the monitor did not say.</param>
public sealed record FoundMonitor(string Id, string Name, string Connector, string Address, IReadOnlyList<byte> Inputs);

/// <summary>A separate program that talks to monitors.</summary>
public interface IMonitorTool
{
    Task<IReadOnlyList<FoundMonitor>> FindAsync();

    /// <returns>The input on show, or null when the monitor does not answer.</returns>
    Task<byte?> ReadAsync(string address);

    /// <returns>False when the monitor refused.</returns>
    Task<bool> SendAsync(string address, byte input);
}
