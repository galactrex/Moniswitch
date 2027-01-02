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

    /// <summary>False when the keyboard may only leave again after someone asks for it.</summary>
    bool MayRecover => true;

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

/// <summary>What this build can do on the system it runs on.</summary>
/// <param name="ListensForShortcut">False where the desktop has to start the swap.</param>
/// <param name="UsesDeskflow">False where Moniswitch sends the keyboard itself.</param>
public sealed record DeskFeatures(bool ListensForShortcut = true, bool UsesDeskflow = true);

/// <summary>A computer that wants to receive the keyboard and is not allowed to yet.</summary>
public sealed record Applicant(string Name, string Pin);

/// <summary>Decides which computer may receive the keyboard, where Moniswitch sends it itself.</summary>
public interface IDoorkeeper
{
    Applicant? Applicant { get; }

    /// <summary>Lets this computer in, and no other from now on.</summary>
    void Allow(Applicant applicant);
}

/// <summary>What Settings needs from the operating system.</summary>
public interface ISystemSettings
{
    /// <summary>What the person is asked, in the words of this system.</summary>
    string StartupLabel { get; }

    /// <summary>Why starting with the computer is not possible, or null when it is.</summary>
    string? StartupProblem { get; }

    void SetStartup(bool enabled);

    /// <summary>What a shortcut in the desktop's own settings has to run, or null when Moniswitch listens itself.</summary>
    string? SwapCommand { get; }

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
