// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Net.Sockets;
using Moniswitch.Core;

namespace Moniswitch.Unix.Sending;

/// <summary>Sends this computer's keyboard and mouse to the other one, and listens for the shortcut that brings them back.</summary>
public sealed class SendLink(SettingsStore store, ICapture capture, string identityPath, IPAddress address, int port = SendServer.Port)
    : IInputLink, IShortcutGuard, IDoorkeeper, IDisposable
{
    private static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan LongestPress = TimeSpan.FromSeconds(3);
    private readonly object _gate = new();
    private SendServer? _server;
    private string? _error;
    private RemoteDesk? _desk;
    private Receiver? _target;
    private bool _wasTaken;
    private bool _isHeld;
    private bool _hasAsked;
    private bool _isWired;

    /// <summary>Raised on any thread when someone pressed the shortcut on the other computer.</summary>
    public event Action? Pressed;

    /// <summary>Raised on any thread with a sentence for the person.</summary>
    public event Action<string>? Interrupted;

    /// <summary>Raised on any thread when a computer connected, left or asked to be let in.</summary>
    public event Action? Changed;

    public string? Pin { get; private set; }
    public Applicant? Applicant => _server?.Applicant;
    public int ListeningOn { get; private set; }
    public bool IsRunning => _server is not null;
    public bool IsClientStable => _server?.Receiver is { } receiver && Environment.TickCount64 - receiver.ConnectedAt >= Settled.TotalMilliseconds;
    public bool IsRemoteActive => Volatile.Read(ref _desk) is not null;
    public string? Problem => _error;

    /// <summary>After the desktop took the keyboard back, only the person may send it away again.</summary>
    public bool MayRecover => !_wasTaken;

    public bool IsRegistered => true;

    public void EnsureStarted()
    {
        if (IsRunning)
        {
            return;
        }

        _error = capture.FindProblem();
        if (_error is not null)
        {
            return;
        }

        if (!_isWired)
        {
            _isWired = true;
            capture.Heard += Hear;
            capture.Lost += () =>
            {
                lock (_gate)
                {
                    _isHeld = false;
                }

                End("This computer took the keyboard back, so the other one no longer gets it.", taken: true);
            };
        }

        SendServer? server = null;
        try
        {
            var identity = Identity.LoadOrCreate(identityPath);
            Pin = Identity.PinOf(identity);
            server = new SendServer(identity, () => store.Current.InputSharing.ReceiverPin);
            server.Changed += Follow;
            ListeningOn = server.Start(address, port);
            (_server, _error) = (server, null);
        }
        catch (Exception exception)
        {
            server?.Dispose();
            _error = exception is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                ? "Another program, such as Deskflow, already shares a keyboard here. Close it first"
                : exception.Message.TrimEnd('.');
        }
    }

    public async Task<bool> WaitForConnectedClientAsync(TimeSpan timeout)
    {
        var until = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (IsRunning && !IsClientStable && Environment.TickCount64 < until)
        {
            await Task.Delay(50);
        }

        return IsClientStable;
    }

    public async Task SetInputTargetAsync(bool remote, bool force = false)
    {
        if (!remote)
        {
            _wasTaken = false;
            End(null);
            await capture.ReleaseAsync();
            return;
        }

        // A switch that failed asks for the keyboard to go back. Not after someone insisted on having it here.
        if (IsRemoteActive || (force && _wasTaken))
        {
            return;
        }

        _hasAsked &= force;
        var target = _server?.Receiver ?? throw new InvalidOperationException("The other computer is not connected.");
        _isHeld = true;
        await capture.HoldAsync();
        lock (_gate)
        {
            if (_isHeld && _server?.Receiver == target)
            {
                _target = target;
                var sharing = store.Current.InputSharing;
                _desk = new RemoteDesk(target.Send, store.Current.Hotkey.ToBinding, target.Screen, target.Minor,
                    sharing.MacPcShortcuts && OperatingSystem.IsMacOS() != (sharing.RemotePlatform == RemotePlatform.MacOS));
                _desk.Enter();
                _wasTaken = false;
                return;
            }
        }

        // One of them went away while the keyboard was being taken.
        await capture.ReleaseAsync();
        throw new InvalidOperationException(_isHeld
            ? "The other computer is not connected."
            : "This computer took the keyboard back at once.");
    }

    public void EnsureFirstInHookChain()
    {
    }

    /// <summary>A key still down would stay down on the other computer, or type on this one.</summary>
    public async Task WaitForShortcutReleaseAsync()
    {
        var until = Environment.TickCount64 + (long)LongestPress.TotalMilliseconds;
        while (Environment.TickCount64 < until)
        {
            lock (_gate)
            {
                if (_desk?.IsQuiet != false)
                {
                    return;
                }
            }

            await Task.Delay(20);
        }
    }

    public void SetBinding(HotkeyBinding binding)
    {
        // Read from the settings at every key press.
    }

    /// <summary>Lets the computer in that is asking, and nobody else from now on.</summary>
    public void Allow(Applicant applicant)
    {
        store.Current.InputSharing.ReceiverPin = applicant.Pin;
        _server?.Recheck();
    }

    public void Stop()
    {
        var server = _server;
        _server = null;
        End(null);
        _ = capture.ReleaseAsync();
        if (server is not null)
        {
            server.Changed -= Follow;
            server.Dispose();
        }
    }

    public void Dispose()
    {
        Stop();
        capture.Dispose();
    }

    private void Hear(Captured item)
    {
        var pressed = false;
        lock (_gate)
        {
            pressed = _desk?.Handle(item) == true;
        }

        if (!pressed)
        {
            return;
        }

        if (!_hasAsked)
        {
            _hasAsked = true;
            Pressed?.Invoke();
            return;
        }

        // The first time did not bring the keyboard home, perhaps because a monitor does not answer.
        End("Your keyboard is back on this computer. The screen did not follow, so change it with its own buttons.", taken: true);
        _ = capture.ReleaseAsync();
    }

    private void Follow()
    {
        if (IsRemoteActive && _server?.Receiver != _target)
        {
            End("The other computer went away, so your keyboard is back here.");
            _ = capture.ReleaseAsync();
        }

        Changed?.Invoke();
    }

    /// <param name="why">Null when someone asked for it.</param>
    /// <param name="taken">True when this desktop took the keyboard, which then must not leave by itself.</param>
    private void End(string? why, bool taken = false)
    {
        lock (_gate)
        {
            if (_desk is null)
            {
                return;
            }

            _desk.Leave();
            (_desk, _target) = (null, null);
            _wasTaken = taken;
        }

        if (why is not null)
        {
            Interrupted?.Invoke(why);
        }
    }
}
