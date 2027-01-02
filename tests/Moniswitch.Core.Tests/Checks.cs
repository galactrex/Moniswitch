// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Core.Tests;

public sealed record Check(string Name, Func<Task> Run)
{
    public Check(string name, Action run) : this(name, () => { run(); return Task.CompletedTask; })
    {
    }
}

public static class Checks
{
    public static async Task<int> RunAsync(IReadOnlyList<Check> checks)
    {
        var failed = 0;
        foreach (var check in checks)
        {
            try
            {
                await check.Run();
                Console.WriteLine($"ok    {check.Name}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.WriteLine($"FAIL  {check.Name}: {exception.Message}");
            }
        }

        Console.WriteLine($"{checks.Count - failed} of {checks.Count} passed.");
        return failed == 0 ? 0 : 1;
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"expected <{expected}>, got <{actual}>");
        }
    }

    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static string TemporaryFolder()
    {
        // Short, because a Mac allows 104 characters for a socket and its temporary folder takes half of them.
        var path = Path.Combine(Path.GetTempPath(), $"moni-{Guid.NewGuid().ToString("N")[..16]}");
        Directory.CreateDirectory(path);
        return path;
    }
}
