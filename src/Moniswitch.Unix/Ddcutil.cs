// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Text.RegularExpressions;
using Moniswitch.Core;

namespace Moniswitch.Unix;

public enum I2cAccess
{
    Allowed,
    NoDevices,
    Denied
}

/// <summary>Talks to monitors on Linux through ddcutil, a separate GPL-2.0 program.</summary>
public sealed partial class Ddcutil(CommandRunner run, Func<I2cAccess> access) : IMonitorTool
{
    private const string Program = "ddcutil";

    public async Task<IReadOnlyList<FoundMonitor>> FindAsync()
    {
        var found = Parse((await run(Program, ["detect", "--terse"])).Output);
        if (!found.Any(item => item.Answers))
        {
            switch (access())
            {
                case I2cAccess.NoDevices:
                    throw new InvalidOperationException(
                        "Linux has not loaded i2c-dev, which carries messages to monitors. Run: sudo modprobe i2c-dev");
                case I2cAccess.Denied:
                    throw new InvalidOperationException(
                        "Your account has no permission to talk to monitors. Install ddcutil's udev rule, or join the i2c group, then log in again.");
            }
        }

        // Each monitor has a bus of its own, and this answer is the slow one.
        return await Task.WhenAll(found.Select(async item =>
            item.Answers ? item.Monitor with { Inputs = await ReadInputsAsync(item.Monitor.Address) } : item.Monitor));
    }

    public async Task<byte?> ReadAsync(string address) =>
        ValuePattern().Match((await run(Program, ["--bus", address, "getvcp", "60", "--terse"])).Output) is { Success: true } match
            ? byte.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : null;

    // ddcutil would check the result itself and call a monitor that went quiet a failure.
    public async Task<bool> SendAsync(string address, byte input) =>
        (await run(Program, ["--bus", address, "setvcp", "60", $"0x{input:x2}", "--noverify"])).ExitCode == 0;

    /// <summary>Looks whether this account may open the devices ddcutil needs. Sends nothing.</summary>
    public static I2cAccess CheckAccess()
    {
        var devices = Directory.GetFiles("/dev", "i2c-*");
        return devices.Length == 0 ? I2cAccess.NoDevices
            : devices.Any(CanOpen) ? I2cAccess.Allowed
            : I2cAccess.Denied;
    }

    private static bool CanOpen(string path)
    {
        try
        {
            using var _ = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            // Busy or gone is not a matter of permission.
            return true;
        }
    }

    private async Task<IReadOnlyList<byte>> ReadInputsAsync(string bus)
    {
        try
        {
            return MonitorCapabilities.ExtractInputCodes((await run(Program, ["--bus", bus, "capabilities", "--terse"])).Output);
        }
        catch (TimeoutException)
        {
            // One slow monitor must not hide the others. It still gets the input it shows.
            return [];
        }
    }

    private static IReadOnlyList<(FoundMonitor Monitor, bool Answers)> Parse(string output)
    {
        var found = new List<(FoundMonitor Monitor, bool Answers)>();
        foreach (var block in BlockPattern().Split(output.ReplaceLineEndings("\n")))
        {
            // "Display 1" starts a monitor that answers, "Invalid display" one that does not.
            var answers = block.StartsWith("Display ", StringComparison.Ordinal);
            if ((!answers && !block.StartsWith("Invalid display", StringComparison.Ordinal)) ||
                BusPattern().Match(block) is not { Success: true } bus ||
                MonitorPattern().Match(block) is not { Success: true } monitor)
            {
                continue;
            }

            var connector = ConnectorPattern().Match(block) is { Success: true } match ? match.Groups[1].Value : "";
            // A monitor can go quiet while it shows another computer. A laptop's own screen never answers,
            // and without a connector the two look the same.
            if (!answers && (connector.Length == 0 || LaptopPattern().IsMatch(connector)))
            {
                continue;
            }

            var name = monitor.Groups[2].Value.Trim();
            found.Add((new FoundMonitor(
                monitor.Groups[0].Value["Monitor:".Length..].Trim(),
                name.Length == 0 ? "Monitor" : name, connector, bus.Groups[1].Value, []), answers));
        }

        // Two of the same model without a serial number differ only in where they are plugged in.
        var twins = found.GroupBy(item => item.Monitor.Id).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        return [.. found.Select(item => twins.Contains(item.Monitor.Id)
            ? (item.Monitor with { Id = $"{item.Monitor.Id}@{(item.Monitor.Connector.Length > 0 ? item.Monitor.Connector : $"bus-{item.Monitor.Address}")}" }, item.Answers)
            : item)];
    }

    [GeneratedRegex(@"\n(?=\S)")]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"I2C bus:\s+/dev/i2c-(\d+)")]
    private static partial Regex BusPattern();

    [GeneratedRegex(@"DRM connector:\s+(?:card\d+-)?(\S+)")]
    private static partial Regex ConnectorPattern();

    [GeneratedRegex("^(eDP|LVDS|DSI)-", RegexOptions.IgnoreCase)]
    private static partial Regex LaptopPattern();

    // Maker, model and serial number. Only the model can hold a colon.
    [GeneratedRegex(@"Monitor:[ \t]+([^:\n]*):(.*):([^:\n]*)")]
    private static partial Regex MonitorPattern();

    // The input is the last byte in each of ddcutil's formats.
    [GeneratedRegex(@"^VCP 60 (?:SNC|XNC|CNC)(?: x[0-9a-f]{2})* x([0-9a-f]{2})\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ValuePattern();
}
