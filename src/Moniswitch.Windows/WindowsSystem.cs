// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Core;

namespace Moniswitch.Windows;

/// <param name="deskflowRoot">Holds the certificate the other computer already trusts.</param>
/// <param name="startupProblem">Set while another Moniswitch owns the start-up entry.</param>
public sealed class WindowsSystem(string deskflowRoot, string? startupProblem) : ISystemSettings
{
    public string StartupLabel => "Start with Windows";
    public string? SwapCommand => null;
    public string? StartupProblem => startupProblem;
    public string? LinkPin => DeskflowBridge.TryGetServerFingerprint(deskflowRoot) is { } pin ? $"SHA256:{pin}" : null;
    public string? FindDeskflow() => DeskflowBridge.FindExecutable();

    public void SetStartup(bool enabled)
    {
        if (startupProblem is null)
        {
            StartupRegistration.Apply(enabled);
        }
    }
}
