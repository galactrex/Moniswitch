// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using System.Text.RegularExpressions;

namespace Moniswitch.Core;

public sealed record InputSource(byte Code, string Name)
{
    public override string ToString() => Name;
}

public readonly record struct DisplayPathIdentity(
    string DisplayName,
    int AdapterHighPart,
    uint AdapterLowPart,
    uint TargetId);

public static partial class DisplayIdentity
{
    /// <returns>The model and connector of a Windows monitor id, without the number Windows may change.</returns>
    public static string? StableKey(string monitorId) =>
        ConnectorPattern().Match(monitorId) is { Success: true } match
            ? $"{match.Groups[1].Value}#{match.Groups[2].Value}".ToUpperInvariant()
            : null;

    [GeneratedRegex(@"DISPLAY#([^#]+)#[^#]*&(UID\d+)(?:#|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectorPattern();

    private const string DisplayMarker = "DISPLAY";

    public static int NumberOf(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return int.MaxValue;
        }

        var markerIndex = displayName.LastIndexOf(DisplayMarker, StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return int.MaxValue;
        }

        var suffix = displayName.AsSpan(markerIndex + DisplayMarker.Length);
        return int.TryParse(suffix, out var number) && number > 0
            ? number
            : int.MaxValue;
    }

    public static string NumberLabel(string? displayName, int fallbackNumber)
    {
        var number = NumberOf(displayName);
        return (number == int.MaxValue ? fallbackNumber : number).ToString("00");
    }

    public static string NumberLabel(int displayNumber, int fallbackNumber) =>
        (displayNumber == int.MaxValue ? fallbackNumber : displayNumber).ToString("00");

    public static IReadOnlyDictionary<string, int> RankTargets(IEnumerable<DisplayPathIdentity> paths)
    {
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths
                     .OrderBy(item => item.TargetId)
                     .ThenBy(item => item.AdapterHighPart)
                     .ThenBy(item => item.AdapterLowPart))
        {
            if (!numbers.ContainsKey(path.DisplayName))
            {
                numbers[path.DisplayName] = numbers.Count + 1;
            }
        }

        return numbers;
    }
}

public sealed record MonitorSnapshot(
    string Id,
    string Name,
    string DisplayName,
    string ProductCode,
    string HardwareId,
    int DisplayNumber,
    Rectangle Bounds,
    IReadOnlyList<InputSource> Inputs,
    byte? CurrentInput,
    bool DdcAvailable);

public static class InputSourceCatalog
{
    public static string NameOf(byte code) => code switch
    {
        0x01 => "VGA 1",
        0x02 => "VGA 2",
        0x03 => "DVI 1",
        0x04 => "DVI 2",
        0x05 => "Composite 1",
        0x06 => "Composite 2",
        0x07 => "S-Video 1",
        0x08 => "S-Video 2",
        0x09 => "Tuner 1",
        0x0A => "Tuner 2",
        0x0B => "Tuner 3",
        0x0C => "Component 1",
        0x0D => "Component 2",
        0x0E => "Component 3",
        0x0F => "DisplayPort 1",
        0x10 => "DisplayPort 2",
        0x11 => "HDMI 1",
        0x12 => "HDMI 2",
        0x1B => "USB-C",
        _ => $"Input 0x{code:X2}"
    };

    // VCP 0x60 is a non-continuous control: only the low byte is defined, and
    // some firmware leaves other data in the reserved high byte.
    public static byte DecodeValue(uint value) => (byte)(value & 0xFF);

    public static byte? AlternativeTo(IEnumerable<InputSource> inputs, byte current) =>
        inputs.FirstOrDefault(input =>
            input.Code != current &&
            input.Name.StartsWith("HDMI", StringComparison.OrdinalIgnoreCase))?.Code
        ?? inputs.FirstOrDefault(input => input.Code != current)?.Code;
}

public static partial class MonitorCapabilities
{
    [GeneratedRegex(@"DISPLAY#([^#]+)#", RegexOptions.IgnoreCase)]
    private static partial Regex ProductCodePattern();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{2}\b")]
    private static partial Regex BytePattern();

    public static string GetProductCode(string hardwareId)
    {
        var match = ProductCodePattern().Match(hardwareId);
        return match.Success ? match.Groups[1].Value : "Unknown monitor";
    }

    public static bool IsGenericDescription(string description) =>
        string.IsNullOrWhiteSpace(description) ||
        description.Contains("Generic PnP", StringComparison.OrdinalIgnoreCase);

    public static string ExtractModel(string capabilities) =>
        ExtractParenthesized(capabilities, "model").Trim();

    public static IReadOnlyList<byte> ExtractInputCodes(string capabilities)
    {
        var block = ExtractParenthesized(capabilities, "60");
        if (string.IsNullOrWhiteSpace(block))
        {
            return [];
        }

        return BytePattern().Matches(block)
            .Select(match => Convert.ToByte(match.Value, 16))
            .Distinct()
            .ToArray();
    }

    private static string ExtractParenthesized(string value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var start = value.IndexOf($"{key}(", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return string.Empty;
        }

        start += key.Length + 1;
        var depth = 1;
        for (var index = start; index < value.Length; index++)
        {
            switch (value[index])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth--;
                    if (depth == 0)
                    {
                        return value[start..index];
                    }

                    break;
            }
        }

        return string.Empty;
    }
}
