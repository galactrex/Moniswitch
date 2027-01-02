// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;
using System.Net.Security;
using System.Threading.Channels;

namespace Moniswitch.Unix.Sending;

/// <summary>One connected computer that may be typed into.</summary>
public sealed class Receiver : IAsyncDisposable
{
    private static readonly TimeSpan SignOfLife = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(9);
    private readonly SslStream _stream;
    private readonly CancellationTokenSource _stop = new();
    // More waiting than this means that the network stopped. Late keys are worse than a lost connection.
    private readonly Channel<byte[]> _waiting = Channel.CreateBounded<byte[]>(1024);

    private Receiver(SslStream stream, string name, int minor, (int, int, int, int) screen) =>
        (_stream, Name, Minor, Screen) = (stream, name, minor, screen);

    public string Name { get; }
    public int Minor { get; }
    public (int X, int Y, int Width, int Height) Screen { get; }
    public long ConnectedAt { get; } = Environment.TickCount64;

    /// <summary>Greets a computer and asks its name. Tells it nothing about this one.</summary>
    public static async Task<(string Name, int Minor)> GreetAsync(SslStream stream, CancellationToken limit)
    {
        await WriteAsync(stream, Wire.Greeting, limit);
        return Wire.NameIn(await ReadAsync(stream, limit)) ?? throw new InvalidDataException("That is not a receiver.");
    }

    public static async Task<Receiver> OpenAsync(SslStream stream, (string Name, int Minor) who, CancellationToken limit)
    {
        await WriteAsync(stream, Wire.AskSize, limit);
        while (true)
        {
            // A clipboard message can come first.
            if (Wire.SizeIn(await ReadAsync(stream, limit)) is { } screen)
            {
                await WriteAsync(stream, Wire.SizeReceived, limit);
                await WriteAsync(stream, Wire.ResetOptions, limit);
                await WriteAsync(stream, Wire.Options, limit);
                return new Receiver(stream, who.Name, who.Minor, screen);
            }
        }
    }

    public void Send(byte[] message)
    {
        if (!_waiting.Writer.TryWrite(message))
        {
            // Not at once: whoever waits for the end would run inside this call.
            _ = _stop.CancelAsync();
        }
    }

    /// <summary>Returns when the connection is over, whatever the reason.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, _stop.Token);
        var parts = new[] { WriteAllAsync(both.Token), ReadAllAsync(both.Token), StayAliveAsync(both.Token) };
        await Task.WhenAny(parts);
        await both.CancelAsync();
        try
        {
            await Task.WhenAll(parts);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            // The other computer went away. Its receiver tries again by itself.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _stream.DisposeAsync();
    }

    private async Task WriteAllAsync(CancellationToken stop)
    {
        await foreach (var message in _waiting.Reader.ReadAllAsync(stop))
        {
            await WriteAsync(_stream, message, stop);
        }
    }

    private async Task ReadAllAsync(CancellationToken stop)
    {
        while (true)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(Silence);
            // What a receiver says is only a sign of life. Its clipboard is not read.
            await ReadAsync(_stream, limit.Token);
        }
    }

    private async Task StayAliveAsync(CancellationToken stop)
    {
        while (true)
        {
            Send(Wire.KeepAlive);
            await Task.Delay(SignOfLife, stop);
        }
    }

    private static async Task WriteAsync(SslStream stream, byte[] message, CancellationToken stop)
    {
        await stream.WriteAsync(Wire.Framed(message), stop);
        await stream.FlushAsync(stop);
    }

    private static async Task<byte[]> ReadAsync(SslStream stream, CancellationToken stop)
    {
        var head = new byte[4];
        await stream.ReadExactlyAsync(head, stop);
        var length = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (length > Wire.Longest)
        {
            throw new InvalidDataException("The message is too long.");
        }

        var message = new byte[length];
        await stream.ReadExactlyAsync(message, stop);
        return message;
    }
}
