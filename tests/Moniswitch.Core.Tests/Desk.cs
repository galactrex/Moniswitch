// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;

namespace Moniswitch.Core.Tests;

/// <summary>A pretend desk that writes down what was asked of it.</summary>
internal sealed class Desk
{
    private readonly List<string> _log = [];

    public Desk(byte shown = 15, SettingsStore? store = null, DeskFeatures? features = null)
    {
        Store = store ?? SettingsTests.Linked();
        Monitors = new FakeMonitors(_log, shown);
        Link = new FakeLink(_log);
        Coordinator = new SwitchCoordinator(Monitors, Store, Link, Shortcut);
        Controller = new DeskController(Monitors, Store, Link, Coordinator, features);
        Settings = new SettingsController(Controller, Store, Coordinator, Link, Shortcut, System);
    }

    public SettingsStore Store { get; }
    public FakeMonitors Monitors { get; }
    public FakeLink Link { get; }
    public FakeShortcut Shortcut { get; } = new();
    public SwitchCoordinator Coordinator { get; }
    public DeskController Controller { get; }
    public FakeSystem System { get; } = new();
    public SettingsController Settings { get; }
    public string Log => string.Join(" ", _log);
}

internal sealed class FakeMonitors(List<string> log, byte shown) : IMonitorControl
{
    public List<MonitorSnapshot> Items { get; } =
        [.. new[] { "left", "main", "right" }.Select((id, index) => new MonitorSnapshot(
            id, id, id, id, id, index + 1, new Rectangle(index * 1920, 0, 1920, 1080),
            [new InputSource(15, "DisplayPort 1"), new InputSource(17, "HDMI 1")], shown, true))];

    public Dictionary<string, byte> Actual { get; } = [];
    public HashSet<string> Broken { get; } = [];
    public HashSet<string> Silent { get; } = [];
    public TaskCompletionSource? Gate { get; set; }
    public TaskCompletionSource? ScanGate { get; set; }
    public Exception? ScanError { get; set; }
    public IReadOnlyList<MonitorSnapshot> Monitors => Items;
    public Rectangle? PrimaryBounds => null;

    public async Task RefreshAsync()
    {
        if (ScanGate is { } gate)
        {
            await gate.Task;
        }

        if (ScanError is { } error)
        {
            throw error;
        }
    }

    public Task<byte?> ReadCurrentInputAsync(string id)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (Actual.TryGetValue(id, out var actual))
        {
            Items[index] = Items[index] with { CurrentInput = actual };
        }

        return Task.FromResult(Items[index].CurrentInput);
    }

    public async Task<bool> SwitchAsync(string id, byte input)
    {
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        log.Add($"{id}:{input}{(Broken.Contains(id) ? "!" : "")}");
        if (Broken.Contains(id))
        {
            throw new InvalidOperationException($"{id} stayed.");
        }

        var index = Items.FindIndex(item => item.Id == id);
        Items[index] = Items[index] with { CurrentInput = input };
        return !Silent.Contains(id);
    }
}

internal sealed class FakeLink(List<string> log) : IInputLink
{
    public bool Connected { get; set; } = true;
    public Exception? TargetError { get; set; }
    public bool IsRunning { get; set; } = true;
    public bool MayRecover { get; set; } = true;
    public bool IsClientStable => Connected;
    public bool IsRemoteActive { get; private set; }
    public string? Problem { get; set; }

    /// <summary>The other computer dropped out and came back, so the keyboard is here again.</summary>
    public void Reconnect() => IsRemoteActive = false;

    public void EnsureStarted()
    {
        log.Add("start");
        IsRunning = true;
    }

    public void Stop()
    {
        log.Add("stop");
        IsRunning = false;
        IsRemoteActive = false;
    }

    public Task<bool> WaitForConnectedClientAsync(TimeSpan timeout)
    {
        log.Add("wait");
        return Task.FromResult(Connected);
    }

    public Task SetInputTargetAsync(bool remote, bool force = false)
    {
        log.Add($"keyboard:{(remote ? "there" : "here")}{(force ? "(force)" : "")}{(TargetError is null ? "" : "!")}");
        if (TargetError is { } error)
        {
            return Task.FromException(error);
        }

        IsRemoteActive = remote;
        return Task.CompletedTask;
    }
}

internal sealed class FakeShortcut : IShortcutGuard
{
    public bool IsRegistered { get; set; } = true;
    public void EnsureFirstInHookChain() { }
    public Task WaitForShortcutReleaseAsync() => Task.CompletedTask;
    public HotkeyBinding? Binding { get; private set; }
    public void SetBinding(HotkeyBinding binding) => Binding = binding;
}

internal sealed class FakeSystem : ISystemSettings
{
    public string? Deskflow { get; set; } = "deskflow-core.exe";
    public bool? Startup { get; private set; }
    public string? StartupProblem => null;
    public string StartupLabel => "Start with Windows";
    public string? SwapCommand => null;
    public string? LinkPin => null;
    public string? StartupError { get; set; }
    public void SetStartup(bool enabled) => Startup = StartupError is null ? enabled : throw new UnauthorizedAccessException(StartupError);
    public string? FindDeskflow() => Deskflow;
}
