// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;
using Moniswitch.Core.Tests;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Unix.Tests;

internal static class ToolTests
{
    // The layouts ddcutil and m1ddc print in their own source code, with made-up monitors.
    private const string TwoMonitors = """
        Display 1
           I2C bus:          /dev/i2c-4
           DRM connector:    card1-DP-1
           drm_connector_id: 102
           Monitor:          DEL:DELL U2720Q:AAA111

        Display 2
           I2C bus:          /dev/i2c-7
           DRM connector:    card1-HDMI-A-1
           Monitor:          AOC:24:G2:

        Invalid display
           I2C bus:          /dev/i2c-9
           DRM connector:    card1-eDP-1
           Monitor:          BOE::
        """;

    private const string Capabilities =
        "Unparsed capabilities string: (prot(monitor)type(LCD)model(U2720Q)cmds(01 02 03)vcp(02 10 60(0F 11 1B) D6(01 04)))";

    private const string MacServices = """
        [1] DELL U2720Q (AAA111)
         - Product name:  DELL U2720Q
         - Manufacturer:  DEL
         - AN Serial:     AAA111
         - Vendor:        4268 (0x10ac)
         - Model:         16615 (0x40e7)
         - Serial:        1 (0x0001)
         - Display ID:    2
         - Registry ID:   0x100000abc
        [2] DELL P2419H (BBB222) - no matching macOS display
         - Product name:  DELL P2419H
         - Manufacturer:  DEL
         - AN Serial:     BBB222
         - Vendor:        4268 (0x10ac)
         - Model:         53465 (0xd0d9)
         - Serial:        2 (0x0002)
         - Display ID:    none (not driven by macOS)
         - Registry ID:   0x100000abd
        [3] Plain (-)
         - Product name:  Plain
         - Manufacturer:  XXX
         - AN Serial:     
         - Vendor:        1 (0x0001)
         - Model:         2 (0x0002)
         - Serial:        0 (0x0000)
         - Display ID:    3
         - Registry ID:   0x100000abe
        [4] (EDID not readable: no device)
        """;

    private const string MacDisplays = """
        [1] DELL U2720Q (11111111-0000-0000-0000-000000000001)
         - Product name:  DELL U2720Q
         - Display ID:    2
         - System UUID:   11111111-0000-0000-0000-000000000001
        [2] Plain (33333333-0000-0000-0000-000000000003)
         - Product name:  Plain
         - Display ID:    3
         - System UUID:   33333333-0000-0000-0000-000000000003
        """;

    private static Ddcutil Linux(FakeRunner runner, I2cAccess access = I2cAccess.Allowed) => new(runner.RunAsync, () => access);

    private static async Task<string> ErrorOf(Func<Task> run)
    {
        try
        {
            await run();
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException)
        {
            return exception.Message;
        }

        throw new InvalidOperationException("expected an error");
    }

    public static IReadOnlyList<Check> All { get; } =
    [
        new("Linux finds monitors, their connector and their inputs", async () =>
        {
            var runner = new FakeRunner().On("detect --terse", TwoMonitors)
                .On("--bus 4 capabilities --terse", Capabilities);
            var found = await Linux(runner).FindAsync();
            Equal(2, found.Count);
            Equal(("DELL U2720Q", "DP-1", "4"), (found[0].Name, found[0].Connector, found[0].Address));
            Equal("15,17,27", string.Join(",", found[0].Inputs));
            // A model name can hold a colon, and an input list can be missing.
            Equal(("24:G2", "HDMI-A-1", 0), (found[1].Name, found[1].Connector, found[1].Inputs.Count));
        }),
        new("Linux keeps a monitor that went quiet, but no laptop screen", async () =>
        {
            var runner = new FakeRunner().On("detect --terse", TwoMonitors.Replace("Display 1", "Invalid display"));
            var found = await Linux(runner, I2cAccess.Denied).FindAsync();
            Equal("DELL U2720Q|24:G2", string.Join("|", found.Select(item => item.Name)));
            // It would only cost time to ask it what it can do.
            True(!runner.Asked.Contains("--bus 4 capabilities --terse"), "the quiet monitor was asked for its inputs");
            Equal((await Linux(new FakeRunner().On("detect --terse", TwoMonitors)).FindAsync())[0].Id, found[0].Id);
        }),
        new("Linux explains missing permission instead of showing only quiet monitors", async () =>
        {
            var quiet = Regex.Replace(TwoMonitors, "^Display [0-9]", "Invalid display", RegexOptions.Multiline);
            True((await ErrorOf(() => Linux(new FakeRunner().On("detect --terse", quiet), I2cAccess.Denied).FindAsync())).Contains("permission"),
                "no word about permission");
            Equal(2, (await Linux(new FakeRunner().On("detect --terse", quiet)).FindAsync()).Count);
        }),
        new("Linux shows the other monitors when one is too slow to list its inputs", async () =>
        {
            var runner = new FakeRunner().On("detect --terse", TwoMonitors).On("--bus 4 capabilities --terse", Capabilities);
            var tool = new Ddcutil((program, arguments) => arguments is ["--bus", "7", "capabilities", ..]
                ? Task.FromException<CommandResult>(new TimeoutException("ddcutil took too long to answer."))
                : runner.RunAsync(program, arguments), () => I2cAccess.Allowed);
            Equal("3|0", string.Join("|", (await tool.FindAsync()).Select(item => item.Inputs.Count)));
        }),
        new("Linux keeps a monitor's id when its bus number changes", async () =>
        {
            async Task<string> Id(string text) => (await Linux(new FakeRunner().On("detect --terse", text)).FindAsync())[0].Id;
            Equal(await Id(TwoMonitors), await Id(TwoMonitors.Replace("i2c-4", "i2c-6")));
        }),
        new("Linux gives identical monitors ids of their own", async () =>
        {
            var twins = TwoMonitors.Replace("AOC:24:G2:", "DEL:DELL U2720Q:AAA111");
            var found = await Linux(new FakeRunner().On("detect --terse", twins)).FindAsync();
            True(found[0].Id != found[1].Id, "both monitors got the same id");
        }),
        new("Linux reads the input from every format ddcutil uses", async () =>
        {
            foreach (var (text, expected) in new (string, byte?)[]
                     {
                         ("VCP 60 SNC x0f", 15), ("VCP 60 XNC x01 x11", 17), ("VCP 60 CNC x00 x12 x0f x1b", 27),
                         ("VCP 60 ERR", null), ("", null)
                     })
            {
                Equal(expected, await Linux(new FakeRunner().On("--bus 4 getvcp 60 --terse", text)).ReadAsync("4"));
            }
        }),
        new("Linux sends the input to that bus only", async () =>
        {
            var runner = new FakeRunner().On("--bus 7 setvcp 60 0x11 --noverify", "");
            True(await Linux(runner).SendAsync("7", 17), "the command was refused");
            Equal("--bus 7 setvcp 60 0x11 --noverify", string.Join("|", runner.Asked));
            True(!await Linux(new FakeRunner()).SendAsync("7", 17), "a failed command counted as sent");
        }),
        new("Linux says what is missing when nothing can be found", async () =>
        {
            var none = new FakeRunner().On("detect --terse", "No displays found.");
            Equal(0, (await Linux(none).FindAsync()).Count);
            True((await ErrorOf(() => Linux(none, I2cAccess.NoDevices).FindAsync())).Contains("i2c-dev"), "no word about the module");
            True((await ErrorOf(() => Linux(none, I2cAccess.Denied).FindAsync())).Contains("permission"), "no word about permission");
        }),
        new("Mac finds monitors, also those showing another computer", async () =>
        {
            var runner = new FakeRunner().On("display list all detailed", MacServices).On("display list detailed", MacDisplays);
            var found = await new M1ddc(runner.RunAsync).FindAsync();
            Equal("DELL U2720Q|DELL P2419H|Plain", string.Join("|", found.Select(item => item.Name)));
            Equal("serial=AAA111|serial=BBB222|uuid=33333333-0000-0000-0000-000000000003",
                string.Join("|", found.Select(item => item.Address)));
            True(found.All(item => item.Inputs.Contains((byte)17)), "HDMI 1 is not offered");
        }),
        new("Mac does not trust a serial two monitors share", async () =>
        {
            var services = MacServices.Replace("AN Serial:     \n", "AN Serial:     AAA111\n");
            var runner = new FakeRunner().On("display list all detailed", services).On("display list detailed", MacDisplays);
            var found = await new M1ddc(runner.RunAsync).FindAsync();
            Equal("uuid=11111111-0000-0000-0000-000000000001|serial=BBB222|uuid=33333333-0000-0000-0000-000000000003",
                string.Join("|", found.Select(item => item.Address)));
        }),
        new("Mac reads and sends the input", async () =>
        {
            var runner = new FakeRunner().On("display serial=AAA111 get input", "3857\n")
                .On("display serial=AAA111 set input 17", "Writing 17\n");
            var tool = new M1ddc(runner.RunAsync);
            // Some monitors leave other data in the high byte: 3857 is 0x0F11.
            Equal((byte?)17, await tool.ReadAsync("serial=AAA111"));
            Equal(null, await tool.ReadAsync("serial=gone"));
            True(await tool.SendAsync("serial=AAA111", 17), "the command was refused");
        }),
        new("a missing program is named", async () =>
        {
            var message = await ErrorOf(() => Commands.RunAsync("moniswitch-no-such-program", []));
            True(message.Contains("moniswitch-no-such-program"), message);
        }),
        new("a program that hangs is stopped", async () =>
        {
            var (program, arguments) = OperatingSystem.IsWindows()
                ? ("ping", new[] { "-n", "30", "127.0.0.1" }) : ("sleep", ["30"]);
            var start = Environment.TickCount64;
            True((await ErrorOf(() => Commands.RunAsync(program, arguments, TimeSpan.FromMilliseconds(300)))).Contains("too long"), "no word about the time");
            True(Environment.TickCount64 - start < 10_000, "it waited for the program");
        })
    ];
}
