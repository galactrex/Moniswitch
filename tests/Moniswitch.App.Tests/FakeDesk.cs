// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using Moniswitch.Core;

namespace Moniswitch.App.Tests;

/// <summary>A pretend desk. Nothing here can reach a monitor or a keyboard.</summary>
internal sealed class FakeDesk : IMonitorControl, IInputLink, IShortcutGuard, ISystemSettings, ILanCanvas, IDoorkeeper
{
    private readonly List<MonitorSnapshot> _all;

    /// <param name="unix">As on Linux and Mac: Moniswitch sends the keyboard itself, and the desktop listens for the shortcut.</param>
    public FakeDesk(bool? sharing = null, bool isPrivate = false, bool unix = false)
    {
        SwapCommand = unix ? "'/opt/moniswitch/Moniswitch' --swap" : null;
        StartupLabel = unix ? "Open when I log in" : "Start with Windows";
        InputSource dp = new(15, "DisplayPort 1"), hdmi = new(17, "HDMI 1"), dvi = new(3, "DVI 1"), vga = new(1, "VGA 1");
        _all =
        [
            Monitor("vg", "P2419H", 3, new Rectangle(-1920, 0, 1920, 1080), dvi, dp, hdmi),
            Monitor("pl", "U2720Q", 1, new Rectangle(0, 0, 1920, 1080), dp, hdmi),
            Monitor("e", "E2216H", 2, new Rectangle(1920, -348, 1080, 1920), vga, dvi, dp)
        ];
        Store = new SettingsStore(Moniswitch.Core.Tests.Checks.TemporaryFolder());
        var settings = Store.Current;
        settings.PrivacyView = isPrivate;
        settings.InputSharing.Enabled = sharing ?? !unix;
        settings.QuickToggleMonitorId = "pl";
        settings.QuickToggleInputA = 15;
        settings.QuickToggleInputB = 17;
        settings.Computers = [new Computer("this", "This PC", true), new Computer("other", "Linux PC", false)];
        foreach (var id in new[] { "vg", "pl", "e" })
        {
            settings.InputOwners.Add(new InputOwner(id, 15, "this"));
        }

        settings.InputOwners.Add(new InputOwner("vg", 17, "other"));
        settings.InputOwners.Add(new InputOwner("pl", 17, "other"));
        settings.Profiles.Add(new SwitchProfile { Name = "Everything here", Assignments = new() { ["vg"] = 15, ["pl"] = 15, ["e"] = 15 } });
        settings.Profiles.Add(new SwitchProfile { Name = "Work", Assignments = new() { ["pl"] = 17, ["gone"] = 15 } });
        var coordinator = new SwitchCoordinator(this, Store, this, this);
        Controller = new DeskController(this, Store, this, coordinator, new DeskFeatures(ListensForShortcut: !unix, UsesDeskflow: !unix));
        Settings = new SettingsController(Controller, Store, coordinator, this, this, this, this);
    }

    public SettingsStore Store { get; }
    public DeskController Controller { get; }
    public SettingsController Settings { get; }
    public string? StartupProblem { get; set; }
    public string StartupLabel { get; }
    public string? SwapCommand { get; }
    public string? LinkPin { get; set; }
    public Applicant? Applicant { get; set; }
    public Applicant? Allowed { get; private set; }

    public void Allow(Applicant applicant)
    {
        Allowed = applicant;
        Applicant = null;
    }

    public string? CanvasError { get; set; }
    public event Action? Changed;
    public string Status { get; private set; } = "Off";
    public bool CanStop { get; set; }
    bool ILanCanvas.IsRunning => Status == "On";
    public List<string> Switches { get; } = [];
    public List<MonitorSnapshot> Connected { get; private set; } = [];
    public string? Refuses { get; set; }
    public bool OtherIsOn { get; set; } = true;
    public TaskCompletionSource? Gate { get; set; }

    public IReadOnlyList<MonitorSnapshot> Monitors => Connected;
    public Rectangle? PrimaryBounds => new Rectangle(0, 0, 1920, 1080);
    public bool IsRunning => true;
    public bool IsClientStable => OtherIsOn;
    public bool IsRemoteActive { get; private set; }
    public string? Problem { get; set; }
    public bool IsRegistered => true;

    public void Change(string id, Func<MonitorSnapshot, MonitorSnapshot> change)
    {
        var index = _all.FindIndex(item => item.Id == id);
        _all[index] = change(_all[index]);
    }

    public void Unplug() => _all.Clear();

    public Task RefreshAsync()
    {
        Connected = [.. _all];
        return Task.CompletedTask;
    }

    public Task<byte?> ReadCurrentInputAsync(string id) => Task.FromResult(Connected.First(item => item.Id == id).CurrentInput);

    public async Task<bool> SwitchAsync(string id, byte input)
    {
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        Switches.Add($"{id}:{input}");
        if (Refuses == id)
        {
            var name = Connected.First(item => item.Id == id).Name;
            throw new InvalidOperationException($"{name} stayed on DisplayPort 1 instead of switching to HDMI 1.");
        }

        Connected = [.. Connected.Select(item => item.Id == id ? item with { CurrentInput = input } : item)];
        return true;
    }

    public void SetStartup(bool enabled) { }
    public string? FindDeskflow() => @"C:\Program Files\Deskflow\deskflow-core.exe";
    public string? FindMoonlight() => @"C:\Program Files\Moonlight Game Streaming\Moonlight.exe";
    public Task PairAsync() => Canvas("Paired");
    public Task StartAsync() => Canvas("On");
    public Task StopAsync() => Canvas("Off");
    public Task<string> GetFirewallRulesAsync() => Task.FromResult("rules");

    private Task Canvas(string status)
    {
        if (CanvasError is { } error)
        {
            return Task.FromException(new InvalidOperationException(error));
        }

        Status = status;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public void EnsureStarted() { }
    public Task<bool> WaitForConnectedClientAsync(TimeSpan timeout) => Task.FromResult(OtherIsOn);
    public void Stop() { }
    public void EnsureFirstInHookChain() { }
    public Task WaitForShortcutReleaseAsync() => Task.CompletedTask;
    public HotkeyBinding? Binding { get; private set; }
    public void SetBinding(HotkeyBinding binding) => Binding = binding;

    public Task SetInputTargetAsync(bool remote, bool force = false)
    {
        IsRemoteActive = remote;
        return Task.CompletedTask;
    }

    private static MonitorSnapshot Monitor(string id, string name, int number, Rectangle bounds, params InputSource[] inputs) =>
        new(id, name, id, id, id, number, bounds, inputs, 15, true);
}
