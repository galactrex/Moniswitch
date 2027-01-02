// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using System.Diagnostics;

namespace Moniswitch.Unix;

public sealed record CommandResult(int ExitCode, string Output);

public delegate Task<CommandResult> CommandRunner(string program, IReadOnlyList<string> arguments);

/// <summary>Runs the separate programs that talk to monitors.</summary>
public static class Commands
{
    // Asking a monitor what it can do takes seconds, and several times that when it answers badly.
    private static readonly TimeSpan LongestRun = TimeSpan.FromSeconds(40);

    // An app opened from the Mac's Finder does not get the PATH of a terminal.
    private static readonly string[] UsualFolders = ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"];

    public static Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments) =>
        RunAsync(program, arguments, LongestRun);

    internal static async Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan longest)
    {
        // Given only a name, .NET would also look in the current folder.
        var path = Find(program) ?? throw new InvalidOperationException(
            $"{program} is not installed. Moniswitch needs it to talk to your monitors.");
        var start = new ProcessStartInfo(path, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["LC_ALL"] = "C";
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"{program} could not start. {exception.Message}", exception);
        }

        var output = process.StandardOutput.ReadToEndAsync();
        // Read as well, because a full pipe would stop the program.
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(longest);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} took too long to answer.");
        }

        await error;
        return new CommandResult(process.ExitCode, await output);
    }

    private static string? Find(string program)
    {
        var file = OperatingSystem.IsWindows() ? program + ".exe" : program;
        // The program that came with Moniswitch goes first.
        return new[] { AppContext.BaseDirectory }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            .Concat(UsualFolders)
            .Where(Path.IsPathRooted)
            .Select(folder => Path.Combine(folder, file))
            .FirstOrDefault(File.Exists);
    }
}
