// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class CoordinatorTests
{
    private const byte Here = 15, There = 17;

    public static IReadOnlyList<Check> All =>
    [
        new("asks, moves the keyboard, then the screen", async () =>
        {
            var desk = new Desk();
            Equal(SwitchState.Done, (await desk.Coordinator.SwitchAsync("main", There)).State);
            Equal("wait keyboard:there main:17", desk.Log);
        }),
        new("coming back never waits for the other computer", async () =>
        {
            var desk = new Desk(shown: There) { Link = { Connected = false } };
            await desk.Coordinator.SwitchAsync("main", Here);
            Equal("keyboard:here main:15", desk.Log);
        }),
        new("nothing moves when the other computer is away", async () =>
        {
            var desk = new Desk { Link = { Connected = false } };
            var outcome = await desk.Coordinator.SwitchAsync("main", There);
            Equal(SwitchState.Failed, outcome.State);
            Equal("wait", desk.Log);
            True(outcome.Reason!.StartsWith("Linux PC did not answer"), outcome.Reason);
        }),
        new("the keyboard returns when the screen refuses", async () =>
        {
            var desk = new Desk { Monitors = { Broken = { "main" } } };
            Equal(SwitchState.Failed, (await desk.Coordinator.SwitchAsync("main", There)).State);
            Equal("wait keyboard:there main:17! keyboard:here(force)", desk.Log);
        }),
        new("the screen stays when the keyboard cannot move", async () =>
        {
            var desk = new Desk { Link = { TargetError = new InvalidOperationException("no handoff") } };
            Equal(SwitchState.Failed, (await desk.Coordinator.SwitchAsync("main", There)).State);
            Equal("wait keyboard:there! keyboard:here(force)! stop", desk.Log);
        }),
        new("no way back means no switch", async () =>
        {
            var desk = new Desk { Shortcut = { IsRegistered = false } };
            Equal(SwitchState.Failed, (await desk.Coordinator.SwitchAsync("main", There)).State);
            Equal("wait", desk.Log);
        }),
        new("a silent monitor is reported as not confirmed", async () =>
        {
            var desk = new Desk { Monitors = { Silent = { "main" } } };
            Equal(SwitchState.NotConfirmed, (await desk.Coordinator.SwitchAsync("main", There)).State);
        }),
        new("another screen leaves the keyboard alone", async () =>
        {
            var desk = new Desk();
            await desk.Coordinator.SwitchAsync("left", Here);
            Equal("left:15", desk.Log);
        }),
        new("everything moves, main monitor first", async () =>
        {
            var desk = new Desk();
            var outcome = await desk.Coordinator.MoveAllToAsync(desk.Store.Current.OtherComputer.Id);
            Equal(SwitchState.Done, outcome.State);
            Equal("wait keyboard:there main:17 left:17", desk.Log);
        }),
        new("one stubborn screen does not undo the others", async () =>
        {
            var desk = new Desk { Monitors = { Broken = { "left" } } };
            var outcome = await desk.Coordinator.MoveAllToAsync(desk.Store.Current.OtherComputer.Id);
            Equal(SwitchState.Partly, outcome.State);
            Equal("main", string.Join(",", outcome.Changed));
            Equal("left", string.Join(",", outcome.Failed));
        }),
        new("the shortcut asks the monitor where it is", async () =>
        {
            var desk = new Desk(shown: Here);
            desk.Monitors.Actual["main"] = There;
            await desk.Coordinator.ToggleAsync();
            Equal("keyboard:here main:15", desk.Log);
        }),
        new("the shortcut never picks another monitor", async () =>
        {
            var desk = new Desk();
            desk.Monitors.Items.RemoveAll(item => item.Id == "main");
            Equal(SwitchState.Failed, (await desk.Coordinator.ToggleAsync()).State);
            Equal("", desk.Log);
            Equal(false, MainMonitor.FillDefaults(desk.Store.Current, desk.Monitors.Monitors, null));
            Equal("main", desk.Store.Current.QuickToggleMonitorId);
        }),
        new("a second switch is refused, not mixed in", async () =>
        {
            var desk = new Desk();
            var gate = desk.Monitors.Gate = new TaskCompletionSource();
            var first = desk.Coordinator.SwitchAsync("main", There);
            Equal(SwitchState.Busy, (await desk.Coordinator.ToggleAsync()).State);
            gate.SetResult();
            Equal(SwitchState.Done, (await first).State);
        }),
        new("without sharing only the screen moves", async () =>
        {
            var desk = new Desk(store: SettingsTests.Unlinked());
            await desk.Coordinator.SwitchAsync("main", There);
            Equal("main:17", desk.Log);
        }),
        new("recovery returns the keyboard and touches no screen", async () =>
        {
            var desk = new Desk(shown: There);
            desk.Coordinator.TrustRoute(true);
            await desk.Coordinator.RecoverAsync();
            Equal("keyboard:there", desk.Log);
            await desk.Coordinator.RecoverAsync();
            Equal("keyboard:there", desk.Log);
        }),
        new("recovery leaves a person on this computer alone", async () =>
        {
            var desk = new Desk(shown: Here);
            desk.Coordinator.TrustRoute(true);
            await desk.Coordinator.RecoverAsync();
            Equal("", desk.Log);
        }),
        new("recovery waits for a route it can trust, a shortcut and the other computer", async () =>
        {
            foreach (var spoil in new Action<Desk>[]
                     {
                         desk => desk.Coordinator.TrustRoute(false),
                         desk => desk.Shortcut.IsRegistered = false,
                         desk => desk.Link.Connected = false
                     })
            {
                var desk = new Desk(shown: There);
                desk.Coordinator.TrustRoute(true);
                spoil(desk);
                await desk.Coordinator.RecoverAsync();
                Equal("", desk.Log);
            }
        }),
        new("recovery survives any failure and tries again", async () =>
        {
            var desk = new Desk(shown: There) { Link = { TargetError = new TimeoutException("gone") } };
            desk.Coordinator.TrustRoute(true);
            await desk.Coordinator.RecoverAsync();
            desk.Link.TargetError = null;
            await desk.Coordinator.RecoverAsync();
            Equal("keyboard:there! keyboard:there", desk.Log);
        }),
        new("a switch makes the route trusted again", async () =>
        {
            var desk = new Desk();
            await desk.Coordinator.SwitchAsync("main", There);
            desk.Link.Reconnect();
            await desk.Coordinator.RecoverAsync();
            Equal("wait keyboard:there main:17 keyboard:there", desk.Log);
        }),
        new("the way home does not need the keyboard link", async () =>
        {
            var desk = new Desk(shown: There) { Link = { TargetError = new TimeoutException("stuck") } };
            Equal(SwitchState.Done, (await desk.Coordinator.SwitchAsync("main", Here)).State);
            Equal("keyboard:here! stop main:15", desk.Log);
        }),
        new("the other screens stay when the main one cannot leave", async () =>
        {
            var desk = new Desk { Monitors = { Broken = { "main" } } };
            Equal(SwitchState.Failed, (await desk.Coordinator.MoveAllToAsync(desk.Store.Current.OtherComputer.Id)).State);
            Equal("wait keyboard:there main:17! keyboard:here(force)", desk.Log);
        }),
        new("the other screens still come home when the main one cannot", async () =>
        {
            var desk = new Desk(shown: There) { Monitors = { Broken = { "main" } } };
            Equal(SwitchState.Partly, (await desk.Coordinator.MoveAllToAsync(desk.Store.Current.ThisComputer.Id)).State);
            True(desk.Log.Contains("left:15") && desk.Log.Contains("right:15"), desk.Log);
        }),
        new("everything never leaves without the keyboard", async () =>
        {
            foreach (var asleep in new[] { true, false })
            {
                var desk = new Desk();
                if (asleep)
                {
                    desk.Monitors.Items[1] = desk.Monitors.Items[1] with { DdcAvailable = false };
                }
                else
                {
                    desk.Store.Current.InputOwners.RemoveAll(item => item.MonitorId == "main");
                }

                Equal(SwitchState.Failed, (await desk.Coordinator.MoveAllToAsync(desk.Store.Current.OtherComputer.Id)).State);
                Equal("", desk.Log);
            }
        }),
        new("a saved route never leaves without the keyboard", async () =>
        {
            var desk = new Desk();
            desk.Monitors.Items.RemoveAll(item => item.Id == "main");
            var outcome = await desk.Coordinator.SwitchAsync(new Dictionary<string, byte> { ["left"] = There, ["right"] = There });
            Equal(SwitchState.Failed, outcome.State);
            Equal("", desk.Log);
        }),
        new("a stopped link is started before asking", async () =>
        {
            var desk = new Desk { Link = { IsRunning = false } };
            await desk.Coordinator.SwitchAsync("main", There);
            Equal("start wait keyboard:there main:17", desk.Log);
        }),
        new("the message names what is wrong with the link", async () =>
        {
            var desk = new Desk { Link = { Connected = false, Problem = "Deskflow is not installed" } };
            var reason = (await desk.Coordinator.SwitchAsync("main", There)).Reason!;
            True(reason.Contains("Deskflow is not installed."), reason);
        }),
        new("the first main monitor is the one Windows calls primary", () =>
        {
            var desk = new Desk(store: new SettingsStore(TemporaryFolder()));
            Equal(true, MainMonitor.FillDefaults(desk.Store.Current, desk.Monitors.Monitors, desk.Monitors.Items[2].Bounds));
            Equal("right", desk.Store.Current.QuickToggleMonitorId);
            Equal<byte?>(Here, desk.Store.Current.QuickToggleInputA);
            Equal<byte?>(There, desk.Store.Current.QuickToggleInputB);
        }),
        new("defaults do not replace a choice the monitor forgot to list", () =>
        {
            var desk = new Desk();
            desk.Store.Current.QuickToggleInputB = 18;
            Equal(false, MainMonitor.FillDefaults(desk.Store.Current, desk.Monitors.Monitors, null));
            Equal<byte?>(18, desk.Store.Current.QuickToggleInputB);
        })
    ];
}
