// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Xml.Linq;
using Moniswitch.Core;
using Moniswitch.Core.Tests;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Unix.Tests;

internal static class SystemTests
{
    public static IReadOnlyList<Check> All { get; } =
    [
        new("only one copy runs, and the second can speak to it", async () =>
        {
            var folder = TemporaryFolder();
            using var first = SingleInstance.TryAcquire(folder)!;
            var heard = new TaskCompletionSource<string>();
            first.Listen(heard.SetResult);
            True(SingleInstance.TryAcquire(folder) is null, "two copies could run");
            True(SingleInstance.Send(folder, SingleInstance.Swap), "the message was not sent");
            Equal(SingleInstance.Swap, await heard.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }),
        new("only known words are passed on", async () =>
        {
            var folder = TemporaryFolder();
            using var first = SingleInstance.TryAcquire(folder)!;
            var heard = new List<string>();
            var done = new TaskCompletionSource();
            first.Listen(word => { heard.Add(word); done.TrySetResult(); });
            SingleInstance.Send(folder, "rm -rf");
            SingleInstance.Send(folder, new string('x', 5000));
            SingleInstance.Send(folder, SingleInstance.Show);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Equal(SingleInstance.Show, string.Join("|", heard));
        }),
        new("a crash does not keep the next start out", () =>
        {
            var folder = TemporaryFolder();
            File.WriteAllText(Path.Combine(folder, "run.lock"), "");
            File.WriteAllText(Path.Combine(folder, "run.sock"), "left behind");
            using var next = SingleInstance.TryAcquire(folder);
            True(next is not null, "the start was refused");
            next!.Listen(_ => { });
            True(SingleInstance.Send(folder, SingleInstance.Show), "nobody listens");
        }),
        new("nobody listening is noticed", () =>
            True(!SingleInstance.Send(TemporaryFolder(), SingleInstance.Show), "it was called sent")),
        new("the Linux start-up entry quotes the program", () =>
        {
            var text = Autostart.DesktopEntry("/opt/my $apps/\"x\"/50%/Moniswitch");
            True(text.Contains("Exec=\"/opt/my \\\\$apps/\\\\\"x\\\\\"/50%%/Moniswitch\" --background\n"), text);
        }),
        new("the Mac start-up entry is valid and quotes the program", () =>
        {
            var text = Autostart.LaunchAgent("/Applications/A & B.app/Contents/MacOS/Moniswitch");
            var words = XDocument.Parse(text).Descendants("array").Single().Elements("string").Select(item => item.Value);
            Equal("/Applications/A & B.app/Contents/MacOS/Moniswitch|--background", string.Join("|", words));
        }),
        new("start-up is written and removed", () =>
        {
            var file = Path.Combine(TemporaryFolder(), "autostart", "moniswitch.desktop");
            var system = new UnixSystem(file, "entry", "", "'/opt/moniswitch/Moniswitch' --swap");
            system.SetStartup(false);
            system.SetStartup(true);
            Equal("entry", File.ReadAllText(file));
            system.SetStartup(false);
            True(!File.Exists(file), "the entry is still there");
        }),
        new("private view hides Linux and Mac folders too", () =>
        {
            foreach (var folder in new[] { "/home/someone/.local/share/Moniswitch", "/Users/someone/Library/Application Support/Moniswitch" })
            {
                Equal("Access to the path 'a hidden folder' is denied.",
                    PrivateText.Hide($"Access to the path '{folder}/settings.json' is denied.", new LanCanvasSettings()));
            }

            Equal("Install ddcutil and/or run it.", PrivateText.Hide("Install ddcutil and/or run it.", new LanCanvasSettings()));
        }),
        new("the command for a shortcut survives spaces and quotes", () =>
            Equal("'/opt/it'\\''s here/Moniswitch' --swap", UnixSystem.SwapCommandFor("/opt/it's here/Moniswitch")))
    ];
}
