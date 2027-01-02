// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Moniswitch.Core;

namespace Moniswitch.Unix.Sending;

/// <summary>Waits for receivers and lets in only the one whose certificate the person allowed.</summary>
/// <param name="allowed">The pin of that certificate, or null when nobody is allowed yet.</param>
public sealed class SendServer(X509Certificate2 identity, Func<string?> allowed) : IDisposable
{
    public const int Port = 24800;
    private static readonly TimeSpan HandshakeLimit = TimeSpan.FromSeconds(10);
    // Strangers can connect too. They must not be able to use up this computer.
    private readonly SemaphoreSlim _handshakes = new(8, 8);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private TcpListener? _listener;
    private Receiver? _receiver;

    public Receiver? Receiver => Volatile.Read(ref _receiver);

    /// <summary>The last computer that asked to be let in.</summary>
    public Applicant? Applicant { get; private set; }

    /// <summary>Raised on any thread when <see cref="Receiver"/> or <see cref="Applicant"/> changed.</summary>
    public event Action? Changed;

    /// <returns>The port it listens on.</returns>
    public int Start(IPAddress address, int port = Port)
    {
        _listener = new TcpListener(address, port);
        if (address.Equals(IPAddress.IPv6Any))
        {
            _listener.Server.DualMode = true;
        }

        _listener.Start();
        _ = AcceptAsync(_listener);
        return ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    /// <summary>Ends a connection that is no longer allowed.</summary>
    public void Recheck()
    {
        Applicant = null;
        _ = Receiver?.DisposeAsync().AsTask();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Dispose();
        _ = Receiver?.DisposeAsync().AsTask();
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(_stop.Token);
                if (_handshakes.Wait(0))
                {
                    _ = ServeAsync(client);
                }
                else
                {
                    client.Dispose();
                }
            }
            catch (SocketException)
            {
                // That caller went away again.
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        var shaking = true;
        void Finish()
        {
            if (shaking)
            {
                shaking = false;
                _handshakes.Release();
            }
        }

        try
        {
            using var _ = client;
            // Waiting to fill a packet would make the pointer stutter.
            client.NoDelay = true;
            await using var stream = new SslStream(client.GetStream());
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(HandshakeLimit);
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = identity,
                ClientCertificateRequired = true,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                // No authority signs these. The pin below decides.
                RemoteCertificateValidationCallback = (_, _, _, _) => true
            }, limit.Token);
            if (stream.RemoteCertificate is not { } certificate)
            {
                // Without a certificate nobody could tell it from a stranger later.
                return;
            }

            var who = await Receiver.GreetAsync(stream, limit.Token);
            var pin = Identity.PinOf(certificate);
            if (!string.Equals(pin, allowed(), StringComparison.OrdinalIgnoreCase))
            {
                Applicant = new Applicant(ShownName(who.Name), pin);
                Changed?.Invoke();
                return;
            }

            await using var receiver = await Receiver.OpenAsync(stream, who, limit.Token);
            Finish();
            await RunAsync(receiver);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or AuthenticationException
            or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Not a receiver, or it left halfway.
        }
        finally
        {
            Finish();
        }
    }

    // A stranger chose this text, and a person will read it next to a button.
    private static string ShownName(string name) => ScreenNames.Clean(name.Length > 40 ? name[..40] : name, "A computer");

    private async Task RunAsync(Receiver receiver)
    {
        Receiver? old;
        lock (_gate)
        {
            // The same computer after its network dropped. Its old connection is dead but does not know it.
            (old, _receiver) = (_receiver, receiver);
            Applicant = null;
        }

        if (old is not null)
        {
            await old.DisposeAsync();
        }

        Changed?.Invoke();
        await receiver.RunAsync(_stop.Token);
        lock (_gate)
        {
            if (_receiver != receiver)
            {
                return;
            }

            _receiver = null;
        }

        Changed?.Invoke();
    }
}
