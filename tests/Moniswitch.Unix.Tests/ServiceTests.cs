// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using Moniswitch.Core.Tests;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Unix.Tests;

internal static class ServiceTests
{
    private sealed class FakeTool : IMonitorTool
    {
        public List<FoundMonitor> Found { get; } =
        [
            new("a", "Left", "HDMI-A-1", "1", [15, 17]),
            new("b", "Right", "DP-2", "2", [])
        ];

        public Dictionary<string, byte?> Showing { get; } = new() { ["1"] = 15, ["2"] = 27 };
        public List<string> Sent { get; } = [];
        public Func<string, byte, byte?>? After { get; set; }
        public bool Refuses { get; set; }
        public string? Hangs { get; set; }

        public Task<IReadOnlyList<FoundMonitor>> FindAsync() => Task.FromResult<IReadOnlyList<FoundMonitor>>([.. Found]);
        public Task<byte?> ReadAsync(string address) => address == Hangs
            ? Task.FromException<byte?>(new TimeoutException("too long")) : Task.FromResult(Showing[address]);

        public Task<bool> SendAsync(string address, byte input)
        {
            Sent.Add($"{address}:{input}");
            if (!Refuses)
            {
                Showing[address] = After is { } after ? after(address, input) : input;
            }

            return Task.FromResult(!Refuses);
        }
    }

    private static readonly ScreenPlace[] Places =
    [
        new("DP-2", new Rectangle(1920, 0, 2560, 1440), IsPrimary: true),
        new("HDMI-1", new Rectangle(0, 0, 1920, 1080), IsPrimary: false)
    ];

    private static async Task<(ToolMonitorService Service, FakeTool Tool)> Scanned(FakeTool? tool = null, params ScreenPlace[] places)
    {
        tool ??= new FakeTool();
        var service = new ToolMonitorService(tool, () => places.Length > 0 ? places : Places, _ => Task.CompletedTask);
        await service.RefreshAsync();
        return (service, tool);
    }

    public static IReadOnlyList<Check> All { get; } =
    [
        new("monitors stand where the desktop says", async () =>
        {
            var (service, _) = await Scanned();
            Equal(new Rectangle(0, 0, 1920, 1080), service.Monitors[0].Bounds);
            Equal(new Rectangle(1920, 0, 2560, 1440), service.Monitors[1].Bounds);
            Equal(new Rectangle(1920, 0, 2560, 1440), service.PrimaryBounds!.Value);
        }),
        new("the one screen and the one monitor left over belong together", async () =>
        {
            var (service, _) = await Scanned(null, new("DP-2", new(0, 0, 10, 10), true), new("odd name", new(10, 0, 20, 20), false));
            Equal(new Rectangle(10, 0, 20, 20), service.Monitors[0].Bounds);
        }),
        new("a place nobody knows is not invented", async () =>
        {
            var (service, _) = await Scanned(null, new("x", new(0, 0, 10, 10), true), new("y", new(10, 0, 20, 20), false));
            True(service.Monitors.All(item => item.Bounds.IsEmpty), "a monitor got a place by guessing");
        }),
        new("two screens with the same name are not told apart by guessing", async () =>
        {
            var tool = new FakeTool();
            tool.Found[1] = tool.Found[1] with { Connector = "HDMI-A-1" };
            var (service, _) = await Scanned(tool, new("HDMI-1", new(0, 0, 10, 10), true), new("HDMI-1", new(10, 0, 20, 20), false));
            True(service.Monitors.All(item => item.Bounds.IsEmpty), "a monitor got a place by guessing");
        }),
        new("an input that shows a picture is offered, listed or not", async () =>
        {
            var (service, _) = await Scanned();
            Equal("USB-C", service.Monitors[1].Inputs.Single().Name);
        }),
        new("a monitor that does not answer stays visible", async () =>
        {
            var tool = new FakeTool();
            tool.Showing["1"] = null;
            var (service, _) = await Scanned(tool);
            Equal((false, true), (service.Monitors[0].DdcAvailable, service.Monitors[1].DdcAvailable));
        }),
        new("a monitor that takes too long counts as quiet and hides no other", async () =>
        {
            var (service, _) = await Scanned(new FakeTool { Hangs = "1" });
            Equal((false, true), (service.Monitors[0].DdcAvailable, service.Monitors[1].DdcAvailable));
            True(!await service.SwitchAsync("a", 17), "it was called confirmed");
        }),
        new("a switch is confirmed by the monitor", async () =>
        {
            var (service, tool) = await Scanned();
            True(await service.SwitchAsync("a", 17), "not confirmed");
            Equal("1:17", string.Join("|", tool.Sent));
            Equal((byte?)17, service.Monitors[0].CurrentInput);
        }),
        new("a monitor that goes quiet after the switch is not called confirmed", async () =>
        {
            var (service, tool) = await Scanned(new FakeTool { After = (_, _) => null });
            True(!await service.SwitchAsync("a", 17), "it was called confirmed");
            Equal(1, tool.Sent.Count);
            Equal((byte?)17, service.Monitors[0].CurrentInput);
        }),
        new("a monitor that stays put is asked again and then named", async () =>
        {
            var (service, tool) = await Scanned(new FakeTool { After = (_, _) => 15 });
            try
            {
                await service.SwitchAsync("a", 17);
            }
            catch (InvalidOperationException exception)
            {
                Equal("Left stayed on DisplayPort 1 instead of switching to HDMI 1.", exception.Message);
                Equal(4, tool.Sent.Count);
                return;
            }

            throw new InvalidOperationException("no error");
        }),
        new("a refused command never counts as a switch", async () =>
        {
            var (service, _) = await Scanned(new FakeTool { Refuses = true });
            try
            {
                await service.SwitchAsync("a", 17);
            }
            catch (InvalidOperationException exception)
            {
                Equal("Left did not accept the switch to HDMI 1.", exception.Message);
                Equal((byte?)15, service.Monitors[0].CurrentInput);
                return;
            }

            throw new InvalidOperationException("no error");
        }),
        new("the last known input stays when a read fails", async () =>
        {
            var (service, tool) = await Scanned();
            tool.Showing["1"] = null;
            Equal((byte?)15, await service.ReadCurrentInputAsync("a"));
            Equal(null, await service.ReadCurrentInputAsync("gone"));
        })
    ];
}
