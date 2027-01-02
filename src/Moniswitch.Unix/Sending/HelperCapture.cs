// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.ComponentModel;
using System.Diagnostics;

namespace Moniswitch.Unix.Sending;

/// <summary>
/// Holds the keyboard on Linux through a small program of its own. If this app
/// crashes or hangs, that program ends and the desktop has the keyboard again.
/// </summary>
public sealed class HelperCapture(string program, params string[] arguments) : ICapture
{
    private const string NoAnswer = "This desktop did not hand over the keyboard";
    private static readonly TimeSpan LongestStart = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestEnd = TimeSpan.FromSeconds(1);
    private readonly SemaphoreSlim _turn = new(1, 1);
    private Process? _process;

    public event Action<Captured>? Heard;
    public event Action? Lost;

    public static HelperCapture ForThisComputer() => new(Path.Combine(AppContext.BaseDirectory, "moniswitch-hold"));

    public string? FindProblem()
    {
        try
        {
            using var process = Start("--check");
            process.StandardInput.Close();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(LongestStart))
            {
                process.Kill();
                return NoAnswer;
            }

            return process.ExitCode == 0 ? null : Sentence(error.Result);
        }
        catch (Win32Exception)
        {
            return "A part of Moniswitch is missing. Install it again";
        }
    }

    public async Task HoldAsync()
    {
        await _turn.WaitAsync();
        try
        {
            if (_process is not null)
            {
                return;
            }

            var process = Start();
            var error = process.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(LongestStart);
            string? first;
            try
            {
                first = await process.StandardOutput.ReadLineAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                first = null;
            }

            if (first != "held")
            {
                await EndAsync(process);
                throw new InvalidOperationException($"{Sentence(await error)}.");
            }

            Volatile.Write(ref _process, process);
            // A thread of its own, because typing must not wait for other work.
            new Thread(() => Listen(process)) { IsBackground = true, Name = "Keyboard" }.Start();
        }
        finally
        {
            _turn.Release();
        }
    }

    public async Task ReleaseAsync()
    {
        await _turn.WaitAsync();
        try
        {
            if (Interlocked.Exchange(ref _process, null) is { } process)
            {
                await EndAsync(process);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _process, null) is { } process)
        {
            process.Kill();
        }
    }

    internal static Captured? Parse(string line)
    {
        var words = line.Split(' ');
        var numbers = new long[words.Length];
        for (var index = words[0] == "k" ? 2 : 1; index < words.Length; index++)
        {
            if (!long.TryParse(words[index], out numbers[index]))
            {
                return null;
            }
        }

        return words switch
        {
            ["k", "d" or "u" or "r", _, _, _, _, _] => new CapturedKey(
                words[1] switch { "d" => KeyMove.Down, "u" => KeyMove.Up, _ => KeyMove.Repeat },
                (int)numbers[2], (uint)numbers[3], (uint)numbers[4], (uint)numbers[5], (int)numbers[6]),
            ["m", _, _] => new CapturedMotion(numbers[1] / 1000.0, numbers[2] / 1000.0),
            ["b", _, _] => new CapturedButton((int)numbers[1], numbers[2] != 0),
            ["w", _, _] => new CapturedWheel((int)numbers[1], (int)numbers[2]),
            _ => null
        };
    }

    private void Listen(Process process)
    {
        try
        {
            while (process.StandardOutput.ReadLine() is { } line && Volatile.Read(ref _process) == process)
            {
                if (Parse(line) is { } item)
                {
                    Heard?.Invoke(item);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // It was ended while this was reading.
        }

        if (Interlocked.CompareExchange(ref _process, null, process) == process)
        {
            process.Dispose();
            Lost?.Invoke();
        }
    }

    private Process Start(params string[] more)
    {
        var start = new ProcessStartInfo(program, [.. arguments, .. more])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        return Process.Start(start)!;
    }

    private static async Task EndAsync(Process process)
    {
        using (process)
        {
            process.StandardInput.Close();
            using var limit = new CancellationTokenSource(LongestEnd);
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
            }
        }
    }

    private static string Sentence(string error) =>
        error.Trim().Split('\n')[0].Trim().TrimEnd('.') is { Length: > 0 } text ? text : NoAnswer;
}
