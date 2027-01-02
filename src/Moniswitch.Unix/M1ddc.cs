// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Text.RegularExpressions;
using Moniswitch.Core;

namespace Moniswitch.Unix;

/// <summary>Talks to monitors on a Mac with an Apple processor through m1ddc, a separate MIT program.</summary>
public sealed partial class M1ddc(CommandRunner run) : IMonitorTool
{
    private const string Program = "m1ddc";

    // m1ddc cannot ask a monitor which inputs it has, so the usual ones are offered.
    private static readonly byte[] UsualInputs = [0x0F, 0x10, 0x11, 0x12, 0x1B];

    public async Task<IReadOnlyList<FoundMonitor>> FindAsync()
    {
        // The first list also has monitors that show another computer. The Mac
        // itself no longer counts those. Both fail when there is nothing to list.
        var services = Parse((await run(Program, ["display", "list", "all", "detailed"])).Output);
        var displays = Parse((await run(Program, ["display", "list", "detailed"])).Output);
        var found = new List<FoundMonitor>();
        foreach (var service in services)
        {
            var serial = service.GetValueOrDefault("AN Serial", "");
            var isUnique = serial.Length > 0 && services.Count(item => item.GetValueOrDefault("AN Serial") == serial) == 1;
            var uuid = displays.FirstOrDefault(item => item.GetValueOrDefault("Display ID") is { Length: > 0 } id &&
                id == service.GetValueOrDefault("Display ID"))?.GetValueOrDefault("System UUID");
            // Without either there is no way to say which monitor is meant.
            if ((isUnique ? $"serial={serial}" : uuid is { Length: > 0 } ? $"uuid={uuid}" : null) is not { } address)
            {
                continue;
            }

            var name = service.GetValueOrDefault("Product name", "Monitor");
            found.Add(new FoundMonitor(address, name, name, address, UsualInputs));
        }

        return found;
    }

    public async Task<byte?> ReadAsync(string address)
    {
        var result = await run(Program, ["display", address, "get", "input"]);
        return result.ExitCode == 0 &&
               uint.TryParse(result.Output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? InputSourceCatalog.DecodeValue(value)
            : null;
    }

    public async Task<bool> SendAsync(string address, byte input) =>
        (await run(Program, ["display", address, "set", "input", input.ToString(CultureInfo.InvariantCulture)])).ExitCode == 0;

    private static List<Dictionary<string, string>> Parse(string output)
    {
        var items = new List<Dictionary<string, string>>();
        foreach (var line in output.Split('\n'))
        {
            if (line.StartsWith('['))
            {
                items.Add([]);
            }
            else if (items.Count > 0 && DetailPattern().Match(line) is { Success: true } detail)
            {
                items[^1][detail.Groups[1].Value] = detail.Groups[2].Value.Trim();
            }
        }

        return items;
    }

    [GeneratedRegex(@"^ - ([^:]+):(.*)$")]
    private static partial Regex DetailPattern();
}
