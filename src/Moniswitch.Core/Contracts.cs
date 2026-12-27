// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;

namespace Moniswitch.Core;

public interface IMonitorControl
{
    IReadOnlyList<MonitorSnapshot> Monitors { get; }
    Rectangle? PrimaryBounds { get; }
    Task RefreshAsync();

    /// <summary>Asks the monitor, because its own buttons can change the input too.</summary>
    Task<byte?> ReadCurrentInputAsync(string monitorId);

    /// <returns>True when the monitor confirmed the new input, false when it did not answer.</returns>
    Task<bool> SwitchAsync(string monitorId, byte input);
}

/// <summary>The program that carries the keyboard and mouse to the other computer.</summary>
public interface IInputLink
{
    bool IsRunning { get; }
    bool IsClientStable { get; }
    bool IsRemoteActive { get; }

    /// <summary>Why the link cannot start, or null when nothing is wrong.</summary>
    string? Problem { get; }

    void EnsureStarted();
    Task<bool> WaitForConnectedClientAsync(TimeSpan timeout);
    Task SetInputTargetAsync(bool remote, bool force = false);
    void Stop();
}

/// <summary>The shortcut listener. It is the way back, so it must work before the keyboard leaves.</summary>
public interface IShortcutGuard
{
    bool IsRegistered { get; }
    void EnsureFirstInHookChain();
    Task WaitForShortcutReleaseAsync();
    void SetBinding(HotkeyBinding binding);
}

/// <summary>What Settings needs from the operating system.</summary>
public interface ISystemSettings
{
    /// <summary>Why starting with the computer is not possible, or null when it is.</summary>
    string? StartupProblem { get; }

    void SetStartup(bool enabled);
    string? FindDeskflow();

    /// <summary>What the other computer uses to recognise this one, or null before the link first ran.</summary>
    string? LinkPin { get; }
}

/// <summary>Shows the Linux desktop on this computer's monitors as a video stream.</summary>
public interface ILanCanvas
{
    bool IsRunning { get; }

    /// <summary>True when stopping can do something, even without a picture.</summary>
    bool CanStop { get; }

    string Status { get; }

    /// <summary>Raised on any thread.</summary>
    event Action? Changed;

    string? FindMoonlight();
    Task PairAsync();
    Task StartAsync();
    Task StopAsync();
    Task<string> GetFirewallRulesAsync();
}
