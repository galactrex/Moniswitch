// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Core;

namespace Moniswitch.Unix;

public sealed class UnixSystem(string startupFile, string startupEntry, string startupLabel, string swapCommand, Func<string?>? pin = null) : ISystemSettings
{
    public static UnixSystem ForThisComputer(string program, Func<string?>? pin = null) => OperatingSystem.IsMacOS()
        ? new(Autostart.MacPath, Autostart.LaunchAgent(program), "Open when I log in", SwapCommandFor(program), pin)
        : new(Autostart.LinuxPath, Autostart.DesktopEntry(program), "Open when I log in", SwapCommandFor(program), pin);

    public string StartupLabel => startupLabel;
    public string? StartupProblem => null;
    public string? SwapCommand => swapCommand;
    public string? FindDeskflow() => null;
    public string? LinkPin => pin?.Invoke();

    public void SetStartup(bool enabled)
    {
        if (enabled)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(startupFile)!);
            File.WriteAllText(startupFile, startupEntry);
        }
        else if (File.Exists(startupFile))
        {
            File.Delete(startupFile);
        }
    }

    internal static string SwapCommandFor(string program) =>
        $"'{program.Replace("'", @"'\''", StringComparison.Ordinal)}' --{SingleInstance.Swap}";
}
