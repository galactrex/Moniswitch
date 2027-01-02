// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Moniswitch.Core;
using Moniswitch.Core.Tests;
using Moniswitch.Unix.Sending;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Unix.Tests;

internal static class SendingTests
{
    private sealed class FakeCapture : ICapture
    {
        public string? Problem { get; set; }
        public string? FindProblem() => Problem;
        public bool IsHeld { get; private set; }
        public Exception? Refuses { get; set; }
        public bool LosesAtOnce { get; set; }
        public event Action<Captured>? Heard;
        public event Action? Lost;

        public Task HoldAsync()
        {
            if (Refuses is { } error)
            {
                return Task.FromException(error);
            }

            IsHeld = true;
            if (LosesAtOnce)
            {
                TakeBack();
            }

            return Task.CompletedTask;
        }

        public Task ReleaseAsync()
        {
            IsHeld = false;
            return Task.CompletedTask;
        }

        public void Hear(params Captured[] items) => Array.ForEach(items, item => Heard?.Invoke(item));

        public void TakeBack()
        {
            IsHeld = false;
            Lost?.Invoke();
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Speaks the receiving side over a real encrypted connection on this computer only.</summary>
    private sealed class FakeReceiver : IDisposable
    {
        private readonly TcpClient _client = new();
        private SslStream _stream = null!;

        public List<string> Got { get; } = [];
        public string ServerPin { get; private set; } = "";

        public static async Task<FakeReceiver> ConnectAsync(int port, X509Certificate2? identity, int minor = 8)
        {
            var receiver = new FakeReceiver();
            await receiver._client.ConnectAsync(IPAddress.Loopback, port);
            receiver._stream = new SslStream(receiver._client.GetStream());
            await receiver._stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "moniswitch",
                ClientCertificates = identity is null ? null : [identity],
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    receiver.ServerPin = Identity.PinOf(certificate!);
                    return true;
                }
            });
            Equal("Barrier", Encoding.ASCII.GetString(await receiver.ReadAsync(), 0, 7));
            await receiver.WriteAsync([.. "Barrier"u8, 0, 1, 0, (byte)minor, 0, 0, 0, 8, .. "linux-pc"u8]);
            return receiver;
        }

        /// <summary>Says how large the screen is and then reads until the connection ends.</summary>
        public async Task RunAsync(bool answers = true)
        {
            try
            {
                while (true)
                {
                    var message = await ReadAsync();
                    var word = Encoding.ASCII.GetString(message, 0, 4);
                    lock (Got)
                    {
                        Got.Add(word is "CALV" ? word : word + Convert.ToHexString(message, 4, message.Length - 4));
                    }

                    if (word == "QINF")
                    {
                        // 1000 by 500, with its left edge at -100.
                        await WriteAsync([.. "DINF"u8, 0xFF, 0x9C, 0, 0, 0x03, 0xE8, 0x01, 0xF4, 0, 0, 0, 0, 0, 0]);
                    }
                    else if (word == "CALV" && answers)
                    {
                        await WriteAsync(message);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
            }
        }

        /// <summary>What arrived after the handshake, without signs of life.</summary>
        public string Since(string word)
        {
            lock (Got)
            {
                return string.Join(" ", Got.SkipWhile(item => !item.StartsWith(word, StringComparison.Ordinal)).Where(item => item != "CALV"));
            }
        }

        public void Dispose() => _client.Dispose();

        private async Task WriteAsync(byte[] message) => await _stream.WriteAsync(Wire.Framed(message));

        private async Task<byte[]> ReadAsync()
        {
            var head = new byte[4];
            await _stream.ReadExactlyAsync(head);
            var message = new byte[BinaryPrimitives.ReadInt32BigEndian(head)];
            await _stream.ReadExactlyAsync(message);
            return message;
        }
    }

    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            var folder = TemporaryFolder();
            Store = new SettingsStore(folder);
            Store.Current.InputSharing.Enabled = true;
            Visitor = Identity.LoadOrCreate(Path.Combine(folder, "visitor.pem"));
            Link = new SendLink(Store, Capture, Path.Combine(folder, "tls", "own.pem"), IPAddress.Loopback, port: 0);
            Link.Interrupted += Told.Add;
            Link.Pressed += () => Presses++;
            Link.EnsureStarted();
        }

        public SettingsStore Store { get; }
        public FakeCapture Capture { get; } = new();
        public X509Certificate2 Visitor { get; }
        public SendLink Link { get; }
        public List<string> Told { get; } = [];
        public int Presses { get; private set; }

        public async Task<FakeReceiver> ConnectAsync(int minor = 8, bool answers = true)
        {
            Store.Current.InputSharing.ReceiverPin = Identity.PinOf(Visitor);
            var receiver = await FakeReceiver.ConnectAsync(Link.ListeningOn, Visitor, minor);
            _ = receiver.RunAsync(answers);
            True(await Link.WaitForConnectedClientAsync(TimeSpan.FromSeconds(5)), "the receiver was not let in");
            return receiver;
        }

        public void Dispose() => Link.Dispose();
    }

    private static CapturedKey Key(KeyMove move, int code, uint symbol, uint character = 0) =>
        new(move, code, symbol, character, symbol);

    private static CapturedKey Down(int code, uint symbol, uint character = 0) => Key(KeyMove.Down, code, symbol, character);
    private static CapturedKey Up(int code, uint symbol) => Key(KeyMove.Up, code, symbol);

    private static readonly CapturedKey ControlDown = Down(29, 0xFFE3), ControlUp = Up(29, 0xFFE3);
    private static readonly CapturedKey AltDown = Down(56, 0xFFE9), AltUp = Up(56, 0xFFE9);
    private static readonly CapturedKey MDown = Down(50, 'm', 'm'), MUp = Up(50, 'm');

    private static (RemoteDesk Desk, Func<string> Sent) Desk(int minor = 8)
    {
        var sent = new List<byte[]>();
        return (new RemoteDesk(sent.Add, () => HotkeyBinding.Default, (-100, 0, 1000, 500), minor), () =>
        {
            var text = string.Join(" ", sent.Select(item => Encoding.ASCII.GetString(item, 0, 4) + Convert.ToHexString(item, 4, item.Length - 4)));
            sent.Clear();
            return text;
        });
    }

    private static async Task Until(Func<bool> condition, string message)
    {
        for (var index = 0; index < 250 && !condition(); index++)
        {
            await Task.Delay(20);
        }

        True(condition(), message);
    }

    public static IReadOnlyList<Check> All { get; } =
    [
        new("keys are sent with their name, modifiers and place", () =>
        {
            var (desk, sent) = Desk();
            desk.Handle(Down(42, 0xFFE1));
            desk.Handle(new CapturedKey(KeyMove.Down, 30, 'A', 'A', 'a'));
            desk.Handle(new CapturedKey(KeyMove.Repeat, 30, 'A', 'A', 'a'));
            desk.Handle(Up(42, 0xFFE1));
            desk.Handle(Up(30, 'a'));
            // Let go by place and under the name it was pressed with, although Shift is already up.
            Equal("DKDNEFE10000002A DKDN00410001001E DKRP004100010001001E00000000 DKUPEFE10000002A DKUP00410000001E", sent());
        }),
        new("a receiver older than 1.8 gets a repeat without a language", () =>
        {
            var (desk, sent) = Desk(minor: 6);
            desk.Handle(Down(30, 'a', 'a'));
            desk.Handle(Key(KeyMove.Repeat, 30, 'a', 'a'));
            True(sent().EndsWith("DKRP006100000001001E", StringComparison.Ordinal), "the extra bytes would end the connection");
        }),
        new("arrows, accents, keypad and other alphabets have their own names", () =>
        {
            Equal(0xEF51, KeyNames.Id(0xFF51, 0));
            Equal(0xEFB5, KeyNames.Id(0xFFB5, '5'));
            Equal(0x0308, KeyNames.Id(0xFE57, 0));
            Equal(0xEF7E, KeyNames.Id(0xFE03, 0));
            Equal(0x0436, KeyNames.Id(0x6D6, 0x0436));
            Equal(0, KeyNames.Id(0x1008FF99, 0));
            Equal(0x148, KeyNames.Place(103));
            Equal(0x15B, KeyNames.Place(125));
            Equal(30, KeyNames.Place(30));
        }),
        new("the pointer stays on the other screen", () =>
        {
            var (desk, sent) = Desk();
            desk.Enter();
            desk.Handle(new CapturedMotion(10.5, -5));
            desk.Handle(new CapturedMotion(5000, 5000));
            desk.Handle(new CapturedMotion(-9000, 0));
            Equal("CINN019000FA000000010000 DMMV019A00F5 DMMV038301F3 DMMVFF9C01F3", sent());
        }),
        new("the shortcut is noticed and its last key is not typed there", () =>
        {
            var (desk, sent) = Desk();
            True(!desk.Handle(MDown), "a plain letter counted as the shortcut");
            desk.Handle(MUp);
            desk.Handle(ControlDown);
            desk.Handle(AltDown);
            sent();
            True(desk.Handle(MDown), "the shortcut was not noticed");
            True(!desk.Handle(Key(KeyMove.Repeat, 50, 'm', 'm')), "holding it counted again");
            Equal("", sent());
            True(!desk.IsQuiet, "the keys are still down");
            desk.Handle(MUp);
            desk.Handle(AltUp);
            desk.Handle(ControlUp);
            True(desk.IsQuiet, "the keys are up");
            desk.Handle(Down(42, 0xFFE1));
            desk.Handle(ControlDown);
            desk.Handle(AltDown);
            True(!desk.Handle(MDown), "another shortcut counted as well");
        }),
        new("the shortcut works with a Russian and a French layout", () =>
        {
            const int held = KeyNames.Control | KeyNames.Alt;
            True(KeyNames.Matches(HotkeyBinding.Default, 0x6D8, 50, held), "no way back with a Russian layout");
            True(!KeyNames.Matches(HotkeyBinding.Default, ',', 50, held), "the comma of a French layout is not M");
            True(KeyNames.Matches(new HotkeyBinding((Keys)'1', true, true, false), '&', 2, held), "no way back with a French layout");
        }),
        new("between a PC and a Mac, Ctrl and Command trade places", () =>
        {
            var sent = new List<string>();
            var desk = new RemoteDesk(item => sent.Add(Encoding.ASCII.GetString(item, 0, 4) + Convert.ToHexString(item, 4, item.Length - 4)),
                () => HotkeyBinding.Default, (0, 0, 100, 100), 8, swapsCommand: true);
            desk.Handle(ControlDown);
            desk.Handle(Down(46, 'c', 'c'));
            Equal("DKDNEFEB0000001D DKDN00630010002E", string.Join(" ", sent));
            desk.Handle(Up(46, 'c'));
            desk.Handle(AltDown);
            True(desk.Handle(MDown), "the shortcut is what is pressed here");
        }),
        new("leaving lets go of every key and button", () =>
        {
            var (desk, sent) = Desk();
            desk.Handle(ControlDown);
            desk.Handle(Down(30, 'a', 'a'));
            desk.Handle(new CapturedButton(1, Down: true));
            sent();
            desk.Leave();
            var text = sent();
            True(text.Contains("DKUPEFE3") && text.Contains("DKUP0061") && text.Contains("DMUP01"), text);
            True(text.EndsWith("COUT", StringComparison.Ordinal), text);
        }),
        new("keys that were down before are not let go there", () =>
        {
            var (desk, sent) = Desk();
            desk.Handle(ControlUp);
            desk.Handle(new CapturedButton(1, Down: false));
            Equal("", sent());
        }),
        new("what someone types cannot end up in a log", () =>
            True(!$"{Down(30, 'a', 'a')}".Contains("97") && !$"{Down(30, 'a', 'a')}".Contains('3'), "the key is printed")),
        new("an allowed computer gets the keyboard and gives it back", async () =>
        {
            using var setup = new Setup();
            using var receiver = await setup.ConnectAsync();
            Equal(setup.Link.Pin, receiver.ServerPin);
            setup.Capture.Hear(Down(30, 'a', 'a'));
            await setup.Link.SetInputTargetAsync(true);
            True(setup.Capture.IsHeld && setup.Link.IsRemoteActive, "the keyboard did not leave");
            setup.Capture.Hear(ControlDown, AltDown, MDown, MUp, AltUp, ControlUp);
            Equal(1, setup.Presses);
            await setup.Link.WaitForShortcutReleaseAsync();
            await setup.Link.SetInputTargetAsync(false);
            setup.Capture.Hear(Down(30, 'a', 'a'));
            True(!setup.Capture.IsHeld && !setup.Link.IsRemoteActive, "the keyboard did not come back");
            await Until(() => receiver.Since("CINN").EndsWith("COUT", StringComparison.Ordinal), "no end");
            True(!receiver.Since("QINF").Contains("DKDN0061"), "a key typed here was sent there");
        }),
        new("a stranger gets nothing, and can be let in on purpose", async () =>
        {
            using var setup = new Setup();
            using (var stranger = await FakeReceiver.ConnectAsync(setup.Link.ListeningOn, setup.Visitor))
            {
                await stranger.RunAsync();
                Equal("", string.Join(" ", stranger.Got));
            }

            Equal(new Applicant("linux-pc", Identity.PinOf(setup.Visitor)), setup.Link.Applicant);
            True(!setup.Link.IsClientStable, "the stranger counts as connected");
            setup.Link.Allow(setup.Link.Applicant!);
            using var known = await FakeReceiver.ConnectAsync(setup.Link.ListeningOn, setup.Visitor);
            _ = known.RunAsync();
            True(await setup.Link.WaitForConnectedClientAsync(TimeSpan.FromSeconds(5)), "it was still refused");
            True(setup.Link.Applicant is null, "it is still asking");
        }),
        new("a computer without a certificate is not even a candidate", async () =>
        {
            using var setup = new Setup();
            try
            {
                using var nameless = await FakeReceiver.ConnectAsync(setup.Link.ListeningOn, identity: null);
                await nameless.RunAsync();
            }
            catch (Exception exception) when (exception is IOException or System.Security.Authentication.AuthenticationException)
            {
            }

            True(setup.Link.Applicant is null, "it could be allowed without a way to know it again");
        }),
        new("when the other computer goes away the keyboard comes back by itself", async () =>
        {
            using var setup = new Setup();
            var receiver = await setup.ConnectAsync();
            await setup.Link.SetInputTargetAsync(true);
            receiver.Dispose();
            await Until(() => !setup.Link.IsRemoteActive && !setup.Capture.IsHeld, "the keyboard is stuck");
            Equal(1, setup.Told.Count);
            True(setup.Link.MayRecover, "a short network drop would need a person");
            using var again = await setup.ConnectAsync();
            await setup.Link.SetInputTargetAsync(true);
            True(setup.Link.IsRemoteActive, "it did not work a second time");
        }),
        new("when this desktop takes the keyboard back, sending stops until someone asks", async () =>
        {
            using var setup = new Setup();
            using var receiver = await setup.ConnectAsync();
            await setup.Link.SetInputTargetAsync(true);
            setup.Capture.Hear(ControlDown);
            setup.Capture.TakeBack();
            setup.Capture.Hear(Down(30, 'a', 'a'));
            True(!setup.Link.IsRemoteActive && !setup.Link.MayRecover, "it would take the keyboard from a lock screen");
            await Until(() => receiver.Since("CINN").EndsWith("COUT", StringComparison.Ordinal), "the other computer was not told");
            True(receiver.Since("CINN").Contains("DKUPEFE3") && !receiver.Since("CINN").Contains("DKDN0061"), receiver.Since("CINN"));
            await setup.Link.SetInputTargetAsync(true);
            True(setup.Link.MayRecover, "asking did not help");
        }),
        new("pressing the shortcut again brings the keyboard home when the switch fails", async () =>
        {
            using var setup = new Setup();
            using var receiver = await setup.ConnectAsync();
            Captured[] shortcut = [ControlDown, AltDown, MDown, MUp, AltUp, ControlUp];
            await setup.Link.SetInputTargetAsync(true);
            setup.Capture.Hear(shortcut);
            // What the coordinator does when the monitor does not answer.
            await setup.Link.SetInputTargetAsync(false);
            await setup.Link.SetInputTargetAsync(true, force: true);
            True(setup.Link.IsRemoteActive, "the first failure follows the picture");
            setup.Capture.Hear(shortcut);
            True(!setup.Link.IsRemoteActive && !setup.Link.MayRecover, "the person is locked out");
            Equal(1, setup.Presses);
            await setup.Link.SetInputTargetAsync(true, force: true);
            True(!setup.Link.IsRemoteActive, "the failed switch took it away again");
            await setup.Link.SetInputTargetAsync(true);
            setup.Capture.Hear(shortcut);
            Equal(2, setup.Presses);
        }),
        new("a keyboard that is lost while it is being taken does not count as sent", async () =>
        {
            using var setup = new Setup();
            using var receiver = await setup.ConnectAsync();
            setup.Capture.LosesAtOnce = true;
            var failed = false;
            try
            {
                await setup.Link.SetInputTargetAsync(true);
            }
            catch (InvalidOperationException)
            {
                failed = true;
            }

            True(failed && !setup.Link.IsRemoteActive, "the screen would leave without the keyboard");
        }),
        new("nothing is sent when the desktop refuses to hand over the keyboard", async () =>
        {
            using var setup = new Setup();
            using var receiver = await setup.ConnectAsync();
            setup.Capture.Refuses = new InvalidOperationException("no");
            try
            {
                await setup.Link.SetInputTargetAsync(true);
                throw new InvalidOperationException("it was called done");
            }
            catch (InvalidOperationException exception)
            {
                Equal("no", exception.Message);
            }

            True(!setup.Link.IsRemoteActive, "it says the keyboard is away");
        }),
        new("the key file is private and the pin stays the same", () =>
        {
            var path = Path.Combine(TemporaryFolder(), "tls", "own.pem");
            using var first = Identity.LoadOrCreate(path);
            using var second = Identity.LoadOrCreate(path);
            Equal(Identity.PinOf(first), Identity.PinOf(second));
            if (!OperatingSystem.IsWindows())
            {
                Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }),
        new("a receiver that goes silent is dropped", async () =>
        {
            using var setup = new Setup();
            using var receiver = await setup.ConnectAsync(answers: false);
            await setup.Link.SetInputTargetAsync(true);
            for (var index = 0; index < 120 && setup.Link.IsRemoteActive; index++)
            {
                await Task.Delay(100);
            }

            True(!setup.Link.IsRemoteActive && !setup.Capture.IsHeld, "the keyboard is stuck with a silent computer");
        })
    ];
}
