// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Reflection;
using System.Runtime.InteropServices;
using Moniswitch.Core.Tests;
using Moniswitch.Unix.Sending;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Unix.Tests;

internal static class CaptureTests
{
    /// <summary>This test program started again, in the place of moniswitch-hold.</summary>
    public static int PretendHelper(string[] arguments)
    {
        if (arguments is ["refuses", ..])
        {
            Console.Error.WriteLine("This desktop is too old.");
            return 3;
        }

        if (arguments is [_, "--check"])
        {
            return 0;
        }

        Console.WriteLine("held");
        Console.WriteLine("k d 30 65 65 97 4096");
        Console.WriteLine("nonsense");
        Console.WriteLine("m -1500 250");
        Console.Out.Flush();
        if (arguments is ["dies"])
        {
            return 5;
        }

        Console.In.ReadToEnd();
        return 0;
    }

    private static HelperCapture Helper(string kind) => new(Environment.ProcessPath!, "--pretend-helper", kind);

    private static async Task Until(Func<bool> condition, string message)
    {
        for (var index = 0; index < 250 && !condition(); index++)
        {
            await Task.Delay(20);
        }

        True(condition(), message);
    }

    public static IReadOnlyList<Check> All { get; } =
    [
        new("the helper's lines become keys and movement", () =>
        {
            Equal(new CapturedKey(KeyMove.Repeat, 30, 65, 65, 97, 4096), HelperCapture.Parse("k r 30 65 65 97 4096"));
            Equal(new CapturedMotion(-1.5, 0.25), HelperCapture.Parse("m -1500 250"));
            Equal(new CapturedButton(3, true), HelperCapture.Parse("b 3 1"));
            Equal(new CapturedWheel(0, -120), HelperCapture.Parse("w 0 -120"));
            foreach (var line in new[] { "", "lost", "k d 30", "m 1 x", "k x 1 1 1 1 1" })
            {
                Equal(null, HelperCapture.Parse(line));
            }
        }),
        new("the helper holds the keyboard until it is released, and can do it again", async () =>
        {
            using var capture = Helper("works");
            Equal(null, capture.FindProblem());
            var heard = new List<Captured>();
            var lost = 0;
            capture.Heard += item => { lock (heard) { heard.Add(item); } };
            capture.Lost += () => lost++;
            for (var round = 1; round <= 2; round++)
            {
                await capture.HoldAsync();
                await Until(() => { lock (heard) { return heard.Count == 2 * round; } }, "the keys did not arrive");
                await capture.ReleaseAsync();
            }

            Equal(0, lost);
        }),
        new("a helper that dies gives the keyboard back", async () =>
        {
            using var capture = Helper("dies");
            var lost = 0;
            capture.Lost += () => Interlocked.Increment(ref lost);
            await capture.HoldAsync();
            await Until(() => lost == 1, "nobody noticed");
            await capture.ReleaseAsync();
        }),
        new("a desktop that refuses says why", async () =>
        {
            using var capture = Helper("refuses");
            Equal("This desktop is too old", capture.FindProblem());
            try
            {
                await capture.HoldAsync();
                throw new InvalidOperationException("it was called done");
            }
            catch (InvalidOperationException exception)
            {
                Equal("This desktop is too old.", exception.Message);
            }
        }),
        new("a missing helper is a sentence and not a crash", () =>
            True(new HelperCapture(Path.Combine(TemporaryFolder(), "gone")).FindProblem()!.Contains("missing"), "no word about it")),
        new("the keys of a Mac have the places of a PC keyboard", () =>
        {
            Equal(new CapturedKey(KeyMove.Down, 50, 'M', 'M', 'm', KeyNames.CapsLock), MacKeys.Translate(KeyMove.Down, 46, 'M', 'm', true));
            Equal(new CapturedKey(KeyMove.Up, 105, 0xFF51, 0, 0xFF51), MacKeys.Translate(KeyMove.Up, 123, '\0', '\0', false));
            Equal(0xFFEBu, MacKeys.Translate(KeyMove.Down, 55, '\0', '\0', false)!.Symbol);
            Equal(null, MacKeys.Translate(KeyMove.Down, 300, '\0', '\0', false));
            var places = Enumerable.Range(0, 128).Select(key => MacKeys.Translate(KeyMove.Down, key, 'x', 'x', false))
                .Where(key => key is not null).Select(key => KeyNames.Place(key!.Code)).ToArray();
            Equal(places.Length, places.Distinct().Count());
        }),
        new("every function asked of macOS exists", () =>
        {
            if (!OperatingSystem.IsMacOS())
            {
                return;
            }

            foreach (var method in typeof(MacCapture).GetMethods(BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (method.GetCustomAttribute<DllImportAttribute>() is { } import)
                {
                    True(NativeLibrary.TryGetExport(NativeLibrary.Load(import.Value), method.Name, out _), method.Name);
                }
            }

            _ = MacCapture.IsAllowed(asks: false);
        })
    ];
}
