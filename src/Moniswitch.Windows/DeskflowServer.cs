// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Moniswitch.Windows;

public sealed class DeskflowServerController : IDisposable
{
    private const int ServerPort = 24800;
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const ushort VirtualKeyF23 = 0x86;
    private const ushort VirtualKeyF24 = 0x87;
    // Held for the life of the app: Windows ends deskflow-core with Moniswitch,
    // even after a crash. An orphan would keep the port and the keyboard.
    private static readonly ChildProcessJob ServerJob = new();
    private readonly Process? _process;
    private readonly bool _ownsProcess;
    private IPEndPoint? _connectedClient;
    private DateTime? _connectedSinceUtc;
    private volatile string? _activeScreen;
    private string _localScreen = "";
    private string _remoteScreen = "";

    private DeskflowServerController(
        string statusText,
        bool isAvailable,
        Process? process = null,
        bool ownsProcess = false)
    {
        StatusText = statusText;
        IsAvailable = isAvailable;
        _process = process;
        _ownsProcess = ownsProcess;
    }

    public string StatusText { get; }
    public bool IsAvailable { get; }
    public bool IsRemoteActive => _activeScreen == _remoteScreen && _remoteScreen.Length > 0;
    public bool IsClientStable => HasConnectedClient() &&
        _connectedSinceUtc is { } since && DateTime.UtcNow - since >= TimeSpan.FromMilliseconds(750);
    public bool IsRunning
    {
        get
        {
            if (!IsAvailable || _process is null)
            {
                return false;
            }

            try
            {
                return !_process.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool HasConnectedClient()
    {
        if (!IsRunning)
        {
            ResetConnectedClient();
            return false;
        }

        try
        {
            var connection = IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpConnections()
                .FirstOrDefault(connection =>
                    connection.LocalEndPoint.Port == ServerPort &&
                    connection.State == TcpState.Established);
            if (connection is null)
            {
                ResetConnectedClient();
                return false;
            }

            if (_connectedClient is null || !_connectedClient.Equals(connection.RemoteEndPoint))
            {
                _connectedClient = connection.RemoteEndPoint;
                _connectedSinceUtc = DateTime.UtcNow;
                // A replacement receiver starts on the server's local screen.
                // Its TCP connection is not a continuation of the old route.
                _activeScreen = _localScreen;
            }

            return true;
        }
        catch (NetworkInformationException)
        {
            ResetConnectedClient();
            return false;
        }
    }

    public async Task<bool> WaitForConnectedClientAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunning)
            {
                return false;
            }

            if (HasConnectedClient() &&
                _connectedSinceUtc is { } connectedSince &&
                DateTime.UtcNow - connectedSince >= TimeSpan.FromMilliseconds(750))
            {
                return true;
            }

            await Task.Delay(150);
        }

        return HasConnectedClient() &&
               _connectedSinceUtc is { } finalConnectedSince &&
               DateTime.UtcNow - finalConnectedSince >= TimeSpan.FromMilliseconds(750);
    }

    private void ResetConnectedClient()
    {
        _connectedClient = null;
        _connectedSinceUtc = null;
        _activeScreen = _localScreen;
    }

    public async Task SetInputTargetAsync(bool remote, bool force = false)
    {
        if (!IsRunning)
        {
            throw new InvalidOperationException("The Deskflow bridge is not running.");
        }

        var target = remote ? _remoteScreen : _localScreen;
        if (!force && _activeScreen == target)
        {
            return;
        }

        var virtualKey = remote ? VirtualKeyF24 : VirtualKeyF23;
        var inputs = new[]
        {
            KeyboardEvent(virtualKey, 0),
            KeyboardEvent(virtualKey, KeyEventKeyUp)
        };
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
        {
            throw new System.ComponentModel.Win32Exception(
                Marshal.GetLastWin32Error(),
                "Windows could not send the private Deskflow handoff signal.");
        }

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (IsRunning && DateTime.UtcNow < deadline)
        {
            if (_activeScreen == target)
            {
                return;
            }
            await Task.Delay(30);
        }
        throw new InvalidOperationException("The input bridge did not confirm the handoff. The monitor was not changed.");
    }

    internal void ObserveStatus(string? line)
    {
        if (line is null) return;
        if (line.Contains("entering screen", StringComparison.Ordinal))
        {
            _activeScreen = _localScreen;
        }
        if (line.Contains("switch from \"", StringComparison.Ordinal))
        {
            if (line.Contains($" to \"{_remoteScreen}\" at ", StringComparison.Ordinal))
                _activeScreen = _remoteScreen;
            else if (line.Contains($" to \"{_localScreen}\" at ", StringComparison.Ordinal))
                _activeScreen = _localScreen;
        }
    }

    private static Input KeyboardEvent(ushort virtualKey, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = virtualKey,
                Flags = flags,
                ExtraInfo = GetMessageExtraInfo()
            }
        }
    };

    public static DeskflowServerController Unavailable(string statusText) => new(statusText, false);

    public static DeskflowServerController StartOrAttach(
        string executable,
        string coreSettings,
        string serverConfiguration,
        string localScreen,
        string remoteScreen)
    {
        foreach (var process in Process.GetProcessesByName("deskflow-core"))
        {
            string? runningPath = null;
            try
            {
                runningPath = process.MainModule?.FileName;
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Processes owned by another account may not expose their image
                // path, and a stopping process can exit during the check.
            }
            finally
            {
                process.Dispose();
            }

            if (string.Equals(runningPath, executable, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Close the existing Deskflow server, then restart input sharing so the correct handoff configuration can load.");
            }
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory
        };
        startInfo.ArgumentList.Add("server");
        startInfo.ArgumentList.Add("--settings");
        startInfo.ArgumentList.Add(coreSettings);

        // The external config is referenced by Deskflow.conf. Touching it here
        // also makes a missing or unwritable configuration fail before launch.
        _ = File.GetLastWriteTimeUtc(serverConfiguration);

        var processStarted = new Process { StartInfo = startInfo };
        var controller = new DeskflowServerController(
            "Input sharing: bridge ready",
            true,
            processStarted,
            ownsProcess: true)
        {
            _localScreen = localScreen,
            _remoteScreen = remoteScreen,
            _activeScreen = localScreen
        };
        processStarted.OutputDataReceived += (_, args) => controller.ObserveStatus(args.Data);
        processStarted.ErrorDataReceived += (_, args) => controller.ObserveStatus(args.Data);
        if (!processStarted.Start()) throw new InvalidOperationException("Deskflow did not start.");
        // Without the job Deskflow still works and still stops on a normal exit.
        _ = ServerJob.TryAdd(processStarted);
        processStarted.BeginOutputReadLine();
        processStarted.BeginErrorReadLine();
        return controller;
    }

    public void Dispose()
    {
        if (_process is null)
        {
            return;
        }

        try
        {
            if (_ownsProcess && !_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(2000);
            }
        }
        catch
        {
            // Windows shutdown or a manual Deskflow stop may win the race.
        }
        finally
        {
            _process.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Message;
        public ushort ParameterLow;
        public ushort ParameterHigh;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, Input[] inputs, int inputSize);

    [DllImport("user32.dll")]
    private static extern UIntPtr GetMessageExtraInfo();
}
