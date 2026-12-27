// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Core;

namespace Moniswitch.Windows;

/// <summary>Keeps one Deskflow server running for as long as input sharing is on.</summary>
/// <param name="deskflowRoot">Holds the certificate the other computer already trusts.</param>
public sealed class DeskflowLink(SettingsStore store, string deskflowRoot) : IInputLink, IDisposable
{
    private DeskflowServerController? _server;

    public bool IsRunning => _server?.IsRunning == true;
    public bool IsClientStable => _server?.IsClientStable == true;
    public bool IsRemoteActive => _server?.IsRemoteActive == true;

    public string? Problem => _server is { IsAvailable: false } server
        ? server.StatusText.Replace("Input sharing: ", "", StringComparison.Ordinal)
        : null;

    public void EnsureStarted()
    {
        if (IsRunning)
        {
            return;
        }

        Stop();
        _server = DeskflowBridge.StartServerIfEnabled(
            store.Current.InputSharing, deskflowRoot, store.Current.Hotkey.ToBinding());
    }

    public Task<bool> WaitForConnectedClientAsync(TimeSpan timeout) =>
        _server?.WaitForConnectedClientAsync(timeout) ?? Task.FromResult(false);

    public Task SetInputTargetAsync(bool remote, bool force = false) =>
        _server?.SetInputTargetAsync(remote, force) ?? Task.CompletedTask;

    public void Stop()
    {
        _server?.Dispose();
        _server = null;
    }

    public void Dispose() => Stop();
}
