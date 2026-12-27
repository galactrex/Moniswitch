// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using Moniswitch.Windows;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class LanCanvasTests
{
    public static IReadOnlyList<Check> All =>
    [
        new("the canvas covers all screens or one", () =>
        {
            var desk = new Desk();
            desk.Monitors.Items[2] = desk.Monitors.Items[2] with { Bounds = new Rectangle(3840, -348, 1080, 1920) };
            var targets = CanvasTarget.From(desk.Monitors.Items, desk.Store.Current);
            Equal("All screens as one,left,main,right", string.Join(",", targets.Select(item => item.Name)));
            Equal(new Rectangle(0, -348, 4920, 1920), targets[0].Bounds);
            Equal(3, targets[0].ScreenCount);
            Equal("main", CanvasTarget.Find(targets, "MAIN")?.Name);
            Equal(3, CanvasTarget.Find(targets, "all")?.ScreenCount);
            Equal(3, CanvasTarget.Find(targets, null)?.ScreenCount);
            Equal(null, CanvasTarget.Find(targets, "unplugged"));
        }),
        new("mirrored monitors are one screen, and one screen is everything", () =>
        {
            var desk = new Desk();
            var first = desk.Monitors.Items[0];
            var targets = CanvasTarget.From([first, first with { Id = "left+2" }], desk.Store.Current);
            Equal(1, targets.Count);
            Equal("left", CanvasTarget.Find(targets, "all")?.Name);
            Equal(null, CanvasTarget.Find([], "all"));
        }),
        new("firewall rules only let this computer in", () =>
        {
            var rules = LanCanvas.BuildFirewallRules("192.0.2.10");
            Equal(3, rules.Split(Environment.NewLine).Length);
            True(rules.Split(Environment.NewLine).All(line => line.StartsWith("sudo ufw allow from 192.0.2.10 to any port ")), rules);
            Throws(() => LanCanvas.BuildFirewallRules("any; reboot"));
        }),
        new("an address that is not one never reaches SSH", async () =>
        {
            foreach (var (host, user) in new[] { ("", "me"), ("box", ""), ("box;reboot", "me"), ("box", "-oProxyCommand=calc"), ("box", "a b") })
            {
                var desk = new Desk();
                desk.Store.Current.LanCanvas.LinuxHost = host;
                desk.Store.Current.LanCanvas.LinuxUser = user;
                using var canvas = new LanCanvas(desk.Store, desk.Monitors);
                try
                {
                    await canvas.GetFirewallRulesAsync();
                    throw new Exception($"{user}@{host} was tried");
                }
                catch (InvalidOperationException exception)
                {
                    True(exception.Message.StartsWith("Fill in"), exception.Message);
                }
            }
        }),
        new("a canvas that could not start says it is off", async () =>
        {
            var desk = Unreachable();
            using var canvas = new LanCanvas(desk.Store, desk.Monitors, () => Bounds(desk));
            var seen = new List<string>();
            canvas.Changed += () => seen.Add(canvas.Status);
            foreach (var action in new[] { canvas.StartAsync, (Func<Task>)canvas.PairAsync })
            {
                seen.Clear();
                try
                {
                    await action();
                    throw new Exception("it started");
                }
                catch (InvalidOperationException)
                {
                    Equal("Starting the Linux side,Off", string.Join(",", seen));
                }
            }
        }),
        new("a screen that was unplugged after the scan is not used", async () =>
        {
            var desk = Unreachable();
            desk.Store.Current.LanCanvas.DisplayTarget = "right";
            using var canvas = new LanCanvas(desk.Store, desk.Monitors, () =>
                Bounds(desk).Where(item => item.Key != "right").ToDictionary());
            try
            {
                await canvas.StartAsync();
                throw new Exception("it started");
            }
            catch (InvalidOperationException exception)
            {
                True(exception.Message.Contains("not connected"), exception.Message);
            }
        }),
        new("Linux can be told to stop without a picture, and silence is reported", async () =>
        {
            var desk = Unreachable();
            using var canvas = new LanCanvas(desk.Store, desk.Monitors);
            True(canvas.CanStop && !canvas.IsRunning, "there is no way to stop");
            try
            {
                await canvas.StopAsync();
                throw new Exception("nobody said that Linux did not answer");
            }
            catch (InvalidOperationException exception)
            {
                True(exception.Message.Contains("did not answer"), exception.Message);
            }

            Equal("Off", canvas.Status);
            True(!new LanCanvas(new Desk().Store, desk.Monitors).CanStop, "there is nothing to stop");
        }),
        new("closing while the canvas starts does not hang", () =>
        {
            var desk = Unreachable();
            var closed = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                // An interface thread that is shutting down: nothing posted to it runs any more.
                SynchronizationContext.SetSynchronizationContext(new DeadContext());
                var canvas = new LanCanvas(desk.Store, desk.Monitors, () => Bounds(desk));
                _ = canvas.StartAsync();
                Thread.Sleep(20);
                canvas.Dispose();
                closed.Set();
            }) { IsBackground = true };
            thread.Start();
            // Dispose gives up after ten seconds. It must not come to that.
            True(closed.Wait(TimeSpan.FromSeconds(8)), "closing waited for a step that could not finish");
        }),
        new("an unused canvas does not hold up closing", () =>
        {
            var desk = new Desk();
            desk.Store.Current.LanCanvas.LinuxHost = "192.0.2.1";
            desk.Store.Current.LanCanvas.LinuxUser = "nobody";
            var started = Environment.TickCount64;
            new LanCanvas(desk.Store, desk.Monitors).Dispose();
            True(Environment.TickCount64 - started < 1000, "closing waited for Linux");
        })
    ];

    private sealed class DeadContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) { }
    }

    private static Dictionary<string, Rectangle> Bounds(Desk desk) =>
        desk.Monitors.Items.ToDictionary(item => item.DisplayName, item => item.Bounds);

    /// <summary>A Linux computer under a reserved name that never resolves, so nothing is contacted.</summary>
    private static Desk Unreachable()
    {
        var desk = new Desk();
        var settings = desk.Store.Current.LanCanvas;
        settings.LinuxHost = "nowhere.invalid";
        settings.LinuxUser = "nobody";
        settings.MoonlightExecutablePath = Environment.ProcessPath;
        return desk;
    }

    private static void Throws(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        throw new Exception("nothing was refused");
    }
}
