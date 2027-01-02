// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Sockets;
using System.Text;

namespace Moniswitch.Unix;

/// <summary>Keeps a second copy from starting, and lets it speak to the first one.</summary>
public sealed class SingleInstance : IDisposable
{
    public const string Show = "show";
    public const string Swap = "swap";
    private const int LongestWord = 16;
    private readonly FileStream _lock;
    private readonly string _path;
    private Socket? _socket;

    private SingleInstance(FileStream file, string path) => (_lock, _path) = (file, path);

    /// <returns>Null when another copy is running.</returns>
    public static SingleInstance? TryAcquire(string folder)
    {
        Directory.CreateDirectory(folder);
        if (!OperatingSystem.IsWindows())
        {
            // Nobody else on this computer may speak to Moniswitch.
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        try
        {
            // The system lets go of the lock when the app ends, also after a crash.
            var file = new FileStream(Path.Combine(folder, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new SingleInstance(file, SocketPath(folder));
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <param name="heard">Called on any thread with <see cref="Show"/> or <see cref="Swap"/>.</param>
    public void Listen(Action<string> heard)
    {
        // The lock proves that whoever made this file is gone.
        File.Delete(_path);
        _socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _socket.Bind(new UnixDomainSocketEndPoint(_path));
        _socket.Listen();
        _ = AcceptAsync(_socket, heard);
    }

    /// <returns>False when nobody is listening.</returns>
    public static bool Send(string folder, string word)
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(SocketPath(folder)));
            socket.Send(Encoding.ASCII.GetBytes(word));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_socket is not null)
        {
            _socket.Dispose();
            File.Delete(_path);
        }

        _lock.Dispose();
    }

    private static string SocketPath(string folder) => Path.Combine(folder, "run.sock");

    private static async Task AcceptAsync(Socket socket, Action<string> heard)
    {
        while (true)
        {
            try
            {
                using var client = await socket.AcceptAsync();
                // A caller that says nothing must not keep the next one waiting.
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var buffer = new byte[LongestWord];
                var length = 0;
                while (length < buffer.Length &&
                       await client.ReceiveAsync(buffer.AsMemory(length), limit.Token) is > 0 and var read)
                {
                    length += read;
                }

                if (Encoding.ASCII.GetString(buffer, 0, length) is (Show or Swap) and var word)
                {
                    heard(word);
                }
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException exception) when (exception.SocketErrorCode == SocketError.OperationAborted)
            {
                return;
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
                // That caller went away. The next one may do better.
            }
        }
    }
}
