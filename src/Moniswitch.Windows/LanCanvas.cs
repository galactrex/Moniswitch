// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Drawing;
using Moniswitch.Core;

namespace Moniswitch.Windows;

/// <summary>
/// Starts Sunshine on the Linux computer over SSH and shows its desktop here
/// with Moonlight. Both stay separate programs.
/// </summary>
public sealed partial class LanCanvas(
    SettingsStore store, IMonitorControl monitors, Func<IReadOnlyDictionary<string, Rectangle>>? currentBounds = null)
    : ILanCanvas, IDisposable
{
    private const int SunshineHttpPort = 47989;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const long WsSysMenu = 0x00080000L;
    private const long WsPopup = 0x80000000L;
    private const long WsExAppWindow = 0x00040000L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoActivate = 0x0010;

    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private Process? _moonlight;
    private bool _senderMayBeRunning;
    private bool _disposed;

    public event Action? Changed;
    public string Status { get; private set; } = "Off";
    public bool IsRunning => _moonlight is { HasExited: false };

    /// <summary>
    /// True without a picture too: Linux may still have its own screens off
    /// after a start that failed halfway or a Moniswitch that was ended.
    /// </summary>
    public bool CanStop => IsRunning || HasConnectionSettings(store.Current.LanCanvas);

    // Away from the interface thread. Closing the app waits for the step that
    // is running, and that step could not finish on the thread that waits.
    public Task PairAsync() => Task.Run(PairCoreAsync);
    public Task StartAsync() => Task.Run(StartCoreAsync);
    public Task StopAsync() => Task.Run(StopCoreAsync);
    public Task<string> GetFirewallRulesAsync() => Task.Run(GetFirewallRulesCoreAsync);

    string? ILanCanvas.FindMoonlight() => FindMoonlight();

    private CanvasTarget ResolveTarget() =>
        CanvasTarget.Find(CanvasTarget.From(PlacedNow(), store.Current), store.Current.LanCanvas.DisplayTarget)
        ?? throw new InvalidOperationException("The screen chosen for the canvas is not connected.");

    /// <summary>The screens where Windows has them now. The last scan may be hours old.</summary>
    private MonitorSnapshot[] PlacedNow()
    {
        var bounds = (currentBounds ?? NativeMethods.GetScreenBounds)();
        return [.. monitors.Monitors.Where(item => bounds.ContainsKey(item.DisplayName))
            .Select(item => item with { Bounds = bounds[item.DisplayName] })];
    }

    public static string? FindMoonlight()
    {
        var candidates = new[]
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Moniswitch",
                "tools",
                "Moonlight",
                "Moonlight.exe"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Moonlight Game Streaming",
                "Moonlight.exe"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Moonlight Game Streaming",
                "Moonlight.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private async Task PairCoreAsync()
    {
        await _operationLock.WaitAsync();
        try
        {
            ThrowIfDisposed();
            var settings = ValidateSettings();
            var target = ResolveTarget();
            SetStatus("Starting the Linux side");
            await StartSenderAsync(settings, target);
            try
            {
                await EnsureSunshineReachableAsync(settings.LinuxHost);
                var pin = RandomNumberGenerator.GetInt32(1000, 10000).ToString("0000");
                SetStatus("Pairing");

                using var pairProcess = StartMoonlight(
                    settings,
                    ["pair", "--pin", pin, settings.LinuxHost],
                    redirectOutput: true);
                await SubmitPairingPinAsync(settings, pairProcess, pin);

                // Moonlight 6.1 keeps its success/already-paired dialog open
                // until somebody clicks OK. The authenticated Sunshine API
                // response above is the hand-off point, so don't turn that
                // harmless modal into a 20-second timeout.
                var pairResult = await WaitForProcessOrCloseAsync(
                    pairProcess,
                    TimeSpan.FromSeconds(4));
                if (pairResult is { ExitCode: not 0 })
                {
                    throw new InvalidOperationException(CleanError(pairResult, "Moonlight pairing failed."));
                }

                SetStatus("Paired");
            }
            finally
            {
                await StopSenderAsync(settings);
            }
        }
        catch
        {
            SetStatus(IsRunning ? "On" : "Off");
            throw;
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private async Task<string> GetFirewallRulesCoreAsync()
    {
        await _operationLock.WaitAsync();
        try
        {
            ThrowIfDisposed();
            var settings = ValidateConnectionSettings();
            var result = await RunSshAsync(settings, "printf '%s\\n' \"$SSH_CONNECTION\"");
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(CleanError(result));
            }

            var peerAddress = result.Output
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();
            return BuildFirewallRules(peerAddress ?? string.Empty);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public static string BuildFirewallRules(string peerAddress)
    {
        if (!IPAddress.TryParse(peerAddress, out var address))
        {
            throw new InvalidOperationException("This PC's network address could not be read.");
        }

        var source = address.ToString();
        return string.Join(
            Environment.NewLine,
            $"sudo ufw allow from {source} to any port 47984:47990 proto tcp",
            $"sudo ufw allow from {source} to any port 48010 proto tcp",
            $"sudo ufw allow from {source} to any port 47998:48000 proto udp");
    }

    private async Task StartCoreAsync()
    {
        await _operationLock.WaitAsync();
        try
        {
            ThrowIfDisposed();
            if (IsRunning)
            {
                SetStatus("On");
                return;
            }

            var settings = ValidateSettings();
            var target = ResolveTarget();
            SetStatus("Starting the Linux side");
            await StartSenderAsync(settings, target);
            try
            {
                await EnsureSunshineReachableAsync(settings.LinuxHost);

                SetStatus("Opening the picture");
                _moonlight = StartMoonlight(
                    settings,
                    [
                        "stream",
                        settings.LinuxHost,
                        "Desktop",
                        "--resolution",
                        $"{target.Bounds.Width}x{target.Bounds.Height}",
                        "--fps",
                        settings.FramesPerSecond.ToString(),
                        "--bitrate",
                        settings.BitrateKbps.ToString(),
                        "--display-mode",
                        "windowed",
                        "--video-codec",
                        "HEVC",
                        "--video-decoder",
                        "hardware",
                        "--capture-system-keys",
                        "never",
                        "--no-multi-controller",
                        "--no-background-gamepad",
                        "--no-vsync",
                        "--no-game-optimization"
                    ],
                    redirectOutput: false);

                await SpanAcrossDisplaysAsync(
                    _moonlight,
                    target.Bounds,
                    TimeSpan.FromSeconds(25));
                // Subscribe first: enabling events reports an exit that has
                // already happened, and only to handlers attached by then.
                _moonlight.Exited += MoonlightExited;
                _moonlight.EnableRaisingEvents = true;
                SetStatus("On");
            }
            catch
            {
                if (_moonlight is not null)
                {
                    EndMoonlight(_moonlight);
                }

                await StopSenderAsync(settings);
                throw;
            }
        }
        catch
        {
            SetStatus(IsRunning ? "On" : "Off");
            throw;
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        await _operationLock.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            SetStatus("Stopping");
            if (_moonlight is not null)
            {
                EndMoonlight(_moonlight);
            }

            var settings = store.Current.LanCanvas;
            var stopped = !HasConnectionSettings(settings) || await StopSenderAsync(settings);
            SetStatus("Off");
            if (!stopped)
            {
                throw new InvalidOperationException(
                    "The Linux computer did not answer, so its own screens may still be off. Check that it is on, then stop again.");
            }
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private async Task StartSenderAsync(LanCanvasSettings settings, CanvasTarget target)
    {
        _senderMayBeRunning = true;
        ProcessResult result;
        try
        {
            result = await RunSshAsync(
                settings,
                $"~/.local/bin/moniswitch-canvas start {target.Bounds.Width} {target.Bounds.Height} {settings.FramesPerSecond}");
        }
        catch (TimeoutException)
        {
            // Linux may already have suspended its physical displays.
            await StopSenderAsync(settings);
            throw;
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(CleanError(result));
        }
    }

    private static async Task SubmitPairingPinAsync(
        LanCanvasSettings settings,
        Process pairProcess,
        string pin)
    {
        ProcessResult? lastResult = null;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            await Task.Delay(400);
            if (pairProcess.HasExited)
            {
                break;
            }

            lastResult = await RunSshAsync(
                settings,
                $"~/.local/bin/moniswitch-canvas pin {pin}");
            if (lastResult.ExitCode == 0)
            {
                return;
            }
        }

        TryStopProcess(pairProcess);
        throw new InvalidOperationException(
            lastResult is null
                ? "Moonlight closed before it was paired."
                : CleanError(lastResult, "The pairing number was not accepted."));
    }

    /// <returns>True when Linux confirmed it.</returns>
    private async Task<bool> StopSenderAsync(LanCanvasSettings settings)
    {
        try
        {
            var result = await RunSshAsync(settings, "~/.local/bin/moniswitch-canvas stop");
            if (result.ExitCode == 0)
            {
                _senderMayBeRunning = false;
                return true;
            }
        }
        catch
        {
            // The caller decides whether anyone needs to know.
        }

        return false;
    }

    private static async Task EnsureSunshineReachableAsync(string host)
    {
        using var client = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await client.ConnectAsync(host, SunshineHttpPort, timeout.Token);
        }
        catch
        {
            throw new InvalidOperationException(
                "Sunshine on the Linux computer cannot be reached. Copy the firewall rules, run them there and try again.");
        }
    }

    private static async Task<ProcessResult> RunSshAsync(LanCanvasSettings settings, string command)
    {
        var ssh = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "OpenSSH",
            "ssh.exe");
        if (!File.Exists(ssh))
        {
            throw new FileNotFoundException("Windows' own SSH client is missing. Add OpenSSH Client in Windows optional features.", ssh);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = ssh,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (!string.IsNullOrWhiteSpace(settings.SshKeyPath))
        {
            startInfo.ArgumentList.Add("-i");
            startInfo.ArgumentList.Add(Environment.ExpandEnvironmentVariables(settings.SshKeyPath));
        }

        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add("BatchMode=yes");
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add("ConnectTimeout=5");
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add("StrictHostKeyChecking=accept-new");
        startInfo.ArgumentList.Add($"{settings.LinuxUser}@{settings.LinuxHost}");
        startInfo.ArgumentList.Add(command);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("SSH did not start.");
        return await WaitForProcessAsync(process, TimeSpan.FromSeconds(20));
    }

    private static Process StartMoonlight(
        LanCanvasSettings settings,
        IReadOnlyList<string> arguments,
        bool redirectOutput)
    {
        var executable = settings.MoonlightExecutablePath;
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
        {
            executable = FindMoonlight();
        }

        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new FileNotFoundException("Moonlight was not found. Install it, or choose where Moonlight.exe is.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("Moonlight did not start.");
    }

    private static async Task<ProcessResult> WaitForProcessAsync(Process process, TimeSpan timeout)
    {
        Task<string>? outputTask = process.StartInfo.RedirectStandardOutput
            ? process.StandardOutput.ReadToEndAsync()
            : null;
        Task<string>? errorTask = process.StartInfo.RedirectStandardError
            ? process.StandardError.ReadToEndAsync()
            : null;

        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            TryStopProcess(process);
            throw new TimeoutException("The Linux computer took too long to answer.");
        }

        return new ProcessResult(
            process.ExitCode,
            outputTask is null ? string.Empty : await outputTask,
            errorTask is null ? string.Empty : await errorTask);
    }

    private static async Task<ProcessResult?> WaitForProcessOrCloseAsync(
        Process process,
        TimeSpan timeout)
    {
        Task<string>? outputTask = process.StartInfo.RedirectStandardOutput
            ? process.StandardOutput.ReadToEndAsync()
            : null;
        Task<string>? errorTask = process.StartInfo.RedirectStandardError
            ? process.StandardError.ReadToEndAsync()
            : null;

        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            TryStopProcess(process);
            return null;
        }

        return new ProcessResult(
            process.ExitCode,
            outputTask is null ? string.Empty : await outputTask,
            errorTask is null ? string.Empty : await errorTask);
    }

    private static async Task<IntPtr> WaitForStreamWindowAsync(Process process, TimeSpan timeout)
    {
        var started = Environment.TickCount64;
        while (Environment.TickCount64 - started < timeout.TotalMilliseconds)
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException("Moonlight closed before the picture arrived.");
            }

            process.Refresh();
            if (process.MainWindowHandle != IntPtr.Zero &&
                process.MainWindowTitle.EndsWith(" - Moonlight", StringComparison.OrdinalIgnoreCase))
            {
                return process.MainWindowHandle;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Moonlight did not show a picture in time.");
    }

    private static async Task SpanAcrossDisplaysAsync(
        Process process,
        Rectangle bounds,
        TimeSpan timeout)
    {
        _ = await WaitForStreamWindowAsync(process, timeout);

        // Moonlight applies its saved window target while the stream changes
        // from the connection view to the decoder view. Reapply the canvas
        // bounds until they remain exact, then report that it is on.
        var started = Environment.TickCount64;
        var stableSamples = 0;
        while (Environment.TickCount64 - started < TimeSpan.FromSeconds(5).TotalMilliseconds)
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException("Moonlight closed before the picture arrived.");
            }

            process.Refresh();
            var window = process.MainWindowHandle;
            if (window != IntPtr.Zero)
            {
                SpanAcrossDisplays(window, bounds);
                await Task.Delay(250);
                stableSamples = GetWindowRect(window, out var actual) &&
                    actual.Left == bounds.Left &&
                    actual.Top == bounds.Top &&
                    actual.Right == bounds.Right &&
                    actual.Bottom == bounds.Bottom
                        ? stableSamples + 1
                        : 0;
                if (stableSamples >= 3)
                {
                    return;
                }
            }
            else
            {
                stableSamples = 0;
                await Task.Delay(100);
            }
        }

        throw new InvalidOperationException("The picture did not stay in place on the screens.");
    }

    private static void SpanAcrossDisplays(IntPtr window, Rectangle bounds)
    {
        var style = GetWindowLongPtr(window, GwlStyle).ToInt64();
        style &= ~(WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox | WsSysMenu);
        style |= WsPopup;
        _ = SetWindowLongPtr(window, GwlStyle, new IntPtr(style));

        var exStyle = GetWindowLongPtr(window, GwlExStyle).ToInt64();
        exStyle &= ~WsExAppWindow;
        exStyle |= WsExToolWindow | WsExNoActivate;
        _ = SetWindowLongPtr(window, GwlExStyle, new IntPtr(exStyle));

        if (!SetWindowPos(
                window,
                IntPtr.Zero,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                SwpFrameChanged | SwpShowWindow | SwpNoActivate))
        {
            throw new InvalidOperationException("The picture could not be placed on the screens.");
        }
    }

    private LanCanvasSettings ValidateSettings()
    {
        var settings = ValidateConnectionSettings();

        settings.FramesPerSecond = Math.Clamp(settings.FramesPerSecond, 30, 120);
        settings.BitrateKbps = Math.Clamp(settings.BitrateKbps, 10000, 150000);
        var moonlight = settings.MoonlightExecutablePath;
        if (string.IsNullOrWhiteSpace(moonlight) || !File.Exists(moonlight))
        {
            settings.MoonlightExecutablePath = FindMoonlight();
        }

        if (string.IsNullOrWhiteSpace(settings.MoonlightExecutablePath))
        {
            throw new InvalidOperationException("Moonlight was not found. Install it, or choose where Moonlight.exe is.");
        }

        return settings;
    }

    private LanCanvasSettings ValidateConnectionSettings()
    {
        var settings = store.Current.LanCanvas;
        if (!HasConnectionSettings(settings) ||
            !SafeHost().IsMatch(settings.LinuxHost) ||
            !SafeUser().IsMatch(settings.LinuxUser))
        {
            throw new InvalidOperationException("Fill in the Linux computer's address and user name first.");
        }

        if (!string.IsNullOrWhiteSpace(settings.SshKeyPath) &&
            !File.Exists(Environment.ExpandEnvironmentVariables(settings.SshKeyPath)))
        {
            throw new InvalidOperationException("The SSH key file was not found.");
        }

        return settings;
    }

    private static bool HasConnectionSettings(LanCanvasSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.LinuxHost) &&
        !string.IsNullOrWhiteSpace(settings.LinuxUser);

    private static string CleanError(ProcessResult result, string fallback = "The Linux computer reported an error.")
    {
        var text = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        var lastLine = text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();
        return string.IsNullOrWhiteSpace(lastLine) ? fallback : lastLine;
    }

    private void EndMoonlight(Process moonlight)
    {
        moonlight.Exited -= MoonlightExited;
        TryStopProcess(moonlight);
        // Cleared first: IsRunning is read from another thread and fails on a disposed process.
        _moonlight = null;
        moonlight.Dispose();
    }

    private void MoonlightExited(object? sender, EventArgs eventArgs)
    {
        SetStatus("Off");
        _ = StopAfterMoonlightExitAsync();
    }

    private async Task StopAfterMoonlightExitAsync()
    {
        try
        {
            await StopAsync();
        }
        catch
        {
            // The next explicit start rechecks and repairs the remote state.
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static void TryStopProcess(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return;
            }

            if (process.CloseMainWindow() && process.WaitForExit(1500))
            {
                return;
            }

            process.Kill(entireProcessTree: true);
            process.WaitForExit(1500);
        }
        catch
        {
            // The process may exit between each check.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            // An unused canvas has nothing to stop, and an SSH attempt would
            // hold up exit while Linux is off.
            if (_senderMayBeRunning || _moonlight is not null)
            {
                StopAsync().Wait(TimeSpan.FromSeconds(10));
            }
        }
        catch
        {
            // App shutdown cannot wait indefinitely for a remote machine.
        }
        finally
        {
            // The lock stays: a step that outlived the wait still releases it.
            _disposed = true;
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9:][A-Za-z0-9._:-]*$")]
    private static partial Regex SafeHost();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]*$")]
    private static partial Regex SafeUser();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern IntPtr GetWindowLongPtr32(IntPtr window, int index);

    private static IntPtr GetWindowLongPtr(IntPtr window, int index) => IntPtr.Size == 8
        ? GetWindowLongPtr64(window, index)
        : GetWindowLongPtr32(window, index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr newValue);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern IntPtr SetWindowLongPtr32(IntPtr window, int index, IntPtr newValue);

    private static IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr newValue) => IntPtr.Size == 8
        ? SetWindowLongPtr64(window, index, newValue)
        : SetWindowLongPtr32(window, index, newValue);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRectangle rectangle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

internal sealed record ProcessResult(int ExitCode, string Output, string Error);
