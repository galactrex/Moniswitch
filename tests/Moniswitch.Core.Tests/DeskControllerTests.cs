// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class DeskControllerTests
{
    private const byte Here = 15, There = 17;

    public static IReadOnlyList<Check> All =>
    [
        new("recovery starts after the first scan that worked", async () =>
        {
            var desk = new Desk(shown: There) { Monitors = { ScanError = new IOException("busy") } };
            await desk.Controller.RefreshAsync();
            await desk.Controller.TickAsync();
            Equal("", desk.Log);
            desk.Monitors.ScanError = null;
            await desk.Controller.RefreshAsync();
            await desk.Controller.TickAsync();
            Equal("keyboard:there", desk.Log);
        }),
        new("saying whose cable it is never moves the keyboard", async () =>
        {
            var desk = await Scanned();
            desk.Controller.Match("main", Here, desk.Store.Current.OtherComputer.Id, windowMonitorId: null);
            Equal<byte?>(Here, desk.Store.Current.QuickToggleInputB);
            await desk.Controller.TickAsync();
            await desk.Controller.RefreshAsync();
            await desk.Controller.TickAsync();
            Equal("", desk.Log);
        }),
        new("choosing another main screen never moves the keyboard", async () =>
        {
            var desk = await Scanned();
            desk.Monitors.Items[0] = desk.Monitors.Items[0] with { CurrentInput = There };
            desk.Controller.UseAsMain("left");
            Equal("left", desk.Store.Current.QuickToggleMonitorId);
            await desk.Controller.TickAsync();
            Equal("", desk.Log);
        }),
        new("the screen you read this on belongs to this computer", async () =>
        {
            foreach (var (input, isThis) in new[] { (Here, false), (There, true) })
            {
                var desk = await Scanned();
                var settings = desk.Store.Current;
                var id = isThis ? settings.ThisComputer.Id : settings.OtherComputer.Id;
                desk.Controller.Match("main", input, id, windowMonitorId: "main");
                Equal<byte?>(Here, settings.QuickToggleInputA);
                Equal<byte?>(There, settings.QuickToggleInputB);
                True(desk.Controller.Notice is not null, "nobody was told");
                desk.Controller.Match("main", input, id, windowMonitorId: "right");
                Equal<byte?>(There, settings.QuickToggleInputA);
            }
        }),
        new("move everything is not offered while the main screen sleeps", async () =>
        {
            var desk = await Scanned();
            Equal(false, desk.Controller.MoveAllTarget?.IsThis);
            desk.Monitors.Items[1] = desk.Monitors.Items[1] with { DdcAvailable = false };
            Equal(null, desk.Controller.MoveAllTarget);
        }),
        new("trying again repeats the same inputs, not the opposite", async () =>
        {
            var desk = await Scanned();
            desk.Monitors.Silent.Add("main");
            await desk.Controller.ToggleAsync();
            Equal(true, desk.Controller.Notice?.CanRetry);
            await desk.Controller.RetryAsync();
            Equal("wait keyboard:there main:17 wait keyboard:there main:17", desk.Log);
        }),
        new("the shortcut waits for the first scan", async () =>
        {
            var desk = new Desk();
            var gate = desk.Monitors.ScanGate = new TaskCompletionSource();
            var scan = desk.Controller.RefreshAsync();
            var toggle = desk.Controller.ToggleAsync();
            Equal("", desk.Log);
            gate.SetResult();
            await Task.WhenAll(scan, toggle);
            Equal("wait keyboard:there main:17", desk.Log);
        }),
        new("settings that cannot be saved are reported", async () =>
        {
            var desk = await Scanned();
            using (File.Open(desk.Store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                desk.Controller.Match("right", There, desk.Store.Current.OtherComputer.Id, windowMonitorId: null);
            }

            True(desk.Controller.Notice?.Text.StartsWith("The settings could not be saved.") == true,
                desk.Controller.Notice?.Text ?? "nobody was told");
        }),
        new("the main screen cannot change halfway through a switch", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            desk.Store.Current.SetOwner("left", 15, "this");
            desk.Store.Current.SetOwner("left", 17, "other");
            desk.Monitors.Gate = new TaskCompletionSource();
            var toggle = desk.Controller.ToggleAsync();
            desk.Controller.UseAsMain("left");
            desk.Controller.Match("main", 15, null, null);
            True(desk.Settings.SetMainScreen("left", 15, 17, null) is not null, "Settings changed it");
            Equal("main 15 17", $"{desk.Store.Current.QuickToggleMonitorId} {desk.Store.Current.QuickToggleInputA} {desk.Store.Current.QuickToggleInputB}");
            True(desk.Store.Current.InputOwners.Any(item => item is { MonitorId: "main", Input: 15 }), "a cable changed");
            desk.Monitors.Gate.SetResult();
            await toggle;
            desk.Controller.UseAsMain("left");
            Equal("left", desk.Store.Current.QuickToggleMonitorId);
        }),
        new("without keyboard sharing any screen can be the main one", async () =>
        {
            var desk = new Desk();
            desk.Store.Current.InputSharing.Enabled = false;
            desk.Store.Current.InputOwners.Clear();
            await desk.Controller.RefreshAsync();
            desk.Controller.UseAsMain("main");
            Equal(null, desk.Controller.Notice);
            desk.Controller.UseAsMain("left");
            Equal("left 15 17", $"{desk.Store.Current.QuickToggleMonitorId} {desk.Store.Current.QuickToggleInputA} {desk.Store.Current.QuickToggleInputB}");
            Equal(null, desk.Controller.Notice);

            desk.Store.Current.InputSharing.Enabled = true;
            desk.Controller.UseAsMain("right");
            Equal("left", desk.Store.Current.QuickToggleMonitorId);
            True(desk.Controller.Notice is not null, "a guess was made about the keyboard");
        }),
        new("a switch the monitor did not confirm interrupts nobody", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            desk.Monitors.Silent.Add("main");
            await desk.Controller.ToggleAsync();
            Equal(false, desk.Controller.Notice?.IsUrgent);
            desk.Monitors.Broken.Add("main");
            await desk.Controller.ToggleAsync();
            Equal(true, desk.Controller.Notice?.IsUrgent);
        }),
        new("a window that fails to draw does not stop switching for good", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            var fails = true;
            desk.Controller.Changed += () =>
            {
                if (fails)
                {
                    fails = false;
                    throw new InvalidOperationException("drawing");
                }
            };
            try
            {
                await desk.Controller.ToggleAsync();
            }
            catch (InvalidOperationException)
            {
            }

            True(!desk.Controller.IsSwitching, "it still thinks it is switching");
            await desk.Controller.ToggleAsync();
            Equal((byte)17, desk.Monitors.Items[1].CurrentInput!.Value);
        }),
        new("private view hides addresses, names and folders in messages", () =>
        {
            var desk = new Desk();
            var canvas = desk.Store.Current.LanCanvas;
            (canvas.LinuxHost, canvas.LinuxUser) = ("box.lan", "sam");
            var messages = new[]
            {
                "sam@box.lan: Permission denied (publickey).", "ssh: connect to host box.lan port 22: refused",
                "connect to host 192.168.1.44 port 22", "connect to host fe80::1c2:3 port 22",
                @"Access to the path 'C:\Users\sam smith\settings.json' is denied.", "home of Sam"
            };
            Equal(messages[0], desk.Controller.Private(messages[0]));
            desk.Controller.Report(messages[0]);
            desk.Settings.SetPrivateView(true);
            foreach (var text in messages.Select(desk.Controller.Private).Append(desk.Controller.Notice!.Text))
            {
                True(!new[] { "sam", "box", "192", "fe80", "Users", "smith" }.Any(item => text!.Contains(item, StringComparison.OrdinalIgnoreCase)), text!);
            }

            Equal("The same screens stay.", desk.Controller.Private("The same screens stay."));
            desk.Link.Problem = @"C:\Users\sam\deskflow-core.exe could not start";
            True(!desk.Controller.KeyboardSentence.Contains("sam"), desk.Controller.KeyboardSentence);
        }),
        new("private view hides model names in messages too", async () =>
        {
            var desk = await Scanned();
            desk.Store.Current.PrivacyView = true;
            desk.Monitors.Broken.Add("left");
            await desk.Controller.SwitchAsync("left", Here);
            Equal("Display 1 stayed.", desk.Controller.Notice?.Text);
        }),
        new("a renumbered monitor keeps its cables, and the old file is kept", async () =>
        {
            var desk = new Desk(store: SettingsTests.Renumbered());
            desk.Monitors.Items[1] = desk.Monitors.Items[1] with { Id = SettingsTests.NewId };
            await desk.Controller.RefreshAsync();
            Equal(SettingsTests.NewId, new SettingsStore(desk.Store.DirectoryPath).Current.QuickToggleMonitorId);
            var copy = File.ReadAllText(Path.Combine(desk.Store.DirectoryPath, "settings.before-monitor-change.json"));
            True(copy.Contains("&0&UID4357"), "the copy is not the old file");
        })
    ];

    private static async Task<Desk> Scanned()
    {
        var desk = new Desk();
        await desk.Controller.RefreshAsync();
        desk.Store.Save();
        return desk;
    }
}
