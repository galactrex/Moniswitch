// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Moniswitch.Windows;

namespace Moniswitch.Core.Tests;

/// <summary>The checks 0.2.0 had for the code that moved here.</summary>
public static class WindowsTests
{
    public static IReadOnlyList<Check> All =>
    [
        new("display numbers and inputs", () =>
        {
            Require(DisplayIdentity.NumberOf(@"\\.\DISPLAY1") == 1, "Windows display 1 was not parsed");
            Require(DisplayIdentity.NumberOf(@"\\.\DISPLAY12") == 12, "multi-digit display number was not parsed");
            Require(DisplayIdentity.NumberOf("unknown") == int.MaxValue, "invalid display name received a number");
            var rankedDisplays = DisplayIdentity.RankTargets([
                new DisplayPathIdentity(@"\\.\DISPLAY1", 0, 1, 0xA100),
                new DisplayPathIdentity(@"\\.\DISPLAY2", 0, 1, 0xA105),
                new DisplayPathIdentity(@"\\.\DISPLAY3", 0, 1, 0xA102)
            ]);
            Require(rankedDisplays[@"\\.\DISPLAY1"] == 1, "first Windows target rank was wrong");
            Require(rankedDisplays[@"\\.\DISPLAY3"] == 2, "second Windows target rank was wrong");
            Require(rankedDisplays[@"\\.\DISPLAY2"] == 3, "third Windows target rank was wrong");
            var routeInputs = new[]
            {
                new InputSource(0x0F, "DisplayPort 1"),
                new InputSource(0x11, "HDMI 1")
            };
            Require(
                InputSourceCatalog.AlternativeTo(routeInputs, 0x11) == 0x0F,
                "live HDMI did not fall back to DisplayPort");
            Require(
                InputSourceCatalog.AlternativeTo(routeInputs, 0x0F) == 0x11,
                "live DisplayPort did not prefer HDMI");
            // Some firmware fills the reserved high byte of VCP 0x60.
            Require(InputSourceCatalog.DecodeValue(0x11) == 0x11, "a plain input value was misread");
            Require(InputSourceCatalog.DecodeValue(0x1111) == 0x11,
                "a reserved high byte in one monitor's reply breaks the whole display scan");
        }),
        new("shortcut keys", () =>
        {
            // Windows hides key-up events from the hook on the secure desktop
            // (Ctrl+Alt+Del, UAC), so tracked keys can be left behind.
            var binding = HotkeyBinding.Default;
            Func<Keys, bool> nothingHeld = _ => false;
            Func<Keys, bool> everythingHeld = _ => true;
            bool Type(ShortcutTracker tracker, Func<Keys, bool>? state, long now, params (Keys Key, bool Down)[] keys) =>
                keys.Select(item => tracker.Observe(item.Key, item.Down, now, state)).ToArray().Any(fired => fired);
            (Keys, bool)[] fullPress =
            [
                (Keys.LControlKey, true), (Keys.LMenu, true), (Keys.M, true),
                (Keys.M, false), (Keys.LMenu, false), (Keys.LControlKey, false)
            ];
            Require(Type(new ShortcutTracker(binding), everythingHeld, 0, fullPress), "the shortcut did not fire");
            Require(Type(new ShortcutTracker(binding), null, 0, fullPress),
                "the return shortcut did not fire while Deskflow consumes keys");
            var stale = new ShortcutTracker(binding);
            Type(stale, everythingHeld, 0, (Keys.LControlKey, true), (Keys.LMenu, true));
            Require(!Type(stale, nothingHeld, 5000, (Keys.M, true), (Keys.M, false),
                    (Keys.LControlKey, true), (Keys.LControlKey, false), (Keys.LMenu, true), (Keys.LMenu, false)),
                "typing after Ctrl+Alt+Del switched the monitor");
            var held = new ShortcutTracker(binding);
            Type(held, everythingHeld, 0, (Keys.LControlKey, true), (Keys.LMenu, true));
            held.ReleaseStaleKeys(null);
            Require(held.AnyDown, "held keys were dropped while the key state is unreliable");
            held.ReleaseStaleKeys(nothingHeld);
            Require(!held.AnyDown, "keys left behind by Ctrl+Alt+Del block every later route");
        }),
        new("screen names", () =>
        {
            Require(ScreenNames.Conflict("My PC", "my-pc", RemotePlatform.Linux),
                "both computers can be given the same screen name");
            Require(!ScreenNames.Conflict("windows-pc", "linux-pc", RemotePlatform.Linux),
                "different screen names were rejected");
        }),
        new("child processes end with Moniswitch", () =>
        {
            // A crash must not leave deskflow-core holding the port and the keyboard.
            using (var orphan = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                       "ping.exe", "-n 30 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!)
            {
                try
                {
                    using (var job = new ChildProcessJob())
                    {
                        Require(job.TryAdd(orphan), "the child process was not tied to Moniswitch");
                        Require(!orphan.HasExited, "the child process stopped early");
                    }

                    Require(orphan.WaitForExit(3000), "a child process outlived Moniswitch");
                }
                finally
                {
                    if (!orphan.HasExited) orphan.Kill();
                }
            }
        }),
        new("Deskflow configuration", () =>
        {
            var root = Checks.TemporaryFolder();
            var serverConfig = DeskflowBridge.WriteServerConfiguration(
                root,
                "windows probe",
                "linux probe",
                new HotkeyBinding(Keys.M, true, true, false));
            var coreSettings = Path.Combine(root, "Deskflow.conf");
            DeskflowBridge.EnsureCoreSettings(coreSettings, root, "windows probe", serverConfig);

            Require(File.Exists(coreSettings), "core settings were not created");
            Require(File.Exists(Path.Combine(root, "tls", "deskflow.pem")), "TLS identity was not created");

            var coreText = File.ReadAllText(coreSettings);
            Require(coreText.Contains("tlsEnabled=true"), "TLS is not enabled");
            Require(coreText.Contains("toFile=false"), "file logging is not disabled");
            Require(coreText.Contains("externalConfig=true"), "external routing config is not enabled");
            Require(coreText.Contains("protocol=barrier"), "Waynergy-compatible protocol is not enabled");

            // Renaming the Windows screen after the first start must reach Deskflow.
            DeskflowBridge.EnsureCoreSettings(coreSettings, root, "renamed windows", serverConfig);
            Require(
                File.ReadAllLines(coreSettings).Count(line => line == "computerName=renamed-windows") == 1 &&
                !File.ReadAllText(coreSettings).Contains("computerName=windows-probe"),
                "a renamed Windows screen kept its old name in Deskflow.conf");
            File.Delete(Path.Combine(root, "tls", "deskflow.pem"));
            DeskflowBridge.EnsureCoreSettings(coreSettings, root, "renamed windows", serverConfig);
            Require(File.Exists(Path.Combine(root, "tls", "deskflow.pem")), "a missing TLS identity was not recreated");

            var legacyCoreSettings = Path.Combine(root, "legacy-deskflow.conf");
            File.WriteAllText(
                legacyCoreSettings,
                "[log]\nlevel=DEBUG\ntoFile=true\n\n[security]\ncheckPeerFingerprints=true\ntlsEnabled=false\n\n[server]\nexternalConfig=true\n");
            DeskflowBridge.OptimizeCoreSettings(legacyCoreSettings);
            var optimizedCoreText = File.ReadAllText(legacyCoreSettings);
            Require(optimizedCoreText.Contains("level=INFO"), "handoff status logging is not enabled");
            Require(optimizedCoreText.Contains("toFile=false"), "legacy file logging was not disabled");
            Require(
                optimizedCoreText.Contains("checkPeerFingerprints=false"),
                "legacy Deskflow settings still require a Waynergy client certificate");
            Require(optimizedCoreText.Contains("tlsEnabled=true"), "legacy Deskflow TLS was not restored");
            Require(
                optimizedCoreText.Contains("protocol=barrier"),
                "legacy Deskflow settings were not upgraded for Waynergy");

            var serverText = File.ReadAllText(serverConfig);
            Require(
                serverText.Contains("clipboardSharing = false"),
                "Waynergy clipboard traffic can still poison the input channel");
            Require(serverText.Contains("heartbeat = 3000"), "Waynergy heartbeat is not enabled");
            Require(
                serverText.Contains("keystroke(F23) = switchToScreen(windows-probe)"),
                "private Windows handoff signal was not written");
            Require(
                serverText.Contains("keystroke(F24) = switchToScreen(linux-probe)"),
                "private Linux handoff signal was not written");
            Require(
                !serverText.Contains("keystroke(Control+Alt+M)") &&
                !serverText.Contains("keystroke(Control+Alt+F24)"),
                "Deskflow still races Moniswitch for the physical shortcut");
            Require(
                !serverText.Contains("section: links"),
                "pointer-edge links can undo the explicit input target");
        }),
        new("Deskflow certificate", () =>
        {
            var root = Checks.TemporaryFolder();
            // TryGetServerFingerprint expects <settings>/deskflow/tls. Verify the
            // generated identity directly by placing it in that production layout.
            var productionRoot = Path.Combine(root, "production");
            var productionDeskflow = Path.Combine(productionRoot, "deskflow");
            Directory.CreateDirectory(productionDeskflow);
            var productionConfig = DeskflowBridge.WriteServerConfiguration(
                productionDeskflow,
                "windows-probe",
                "linux-probe",
                new HotkeyBinding(Keys.M, true, true, false));
            DeskflowBridge.EnsureCoreSettings(
                Path.Combine(productionDeskflow, "Deskflow.conf"),
                productionDeskflow,
                "windows-probe",
                productionConfig);
            var fingerprint = DeskflowBridge.TryGetServerFingerprint(productionRoot);
            Require(fingerprint is { Length: 64 }, "SHA-256 fingerprint was not produced");
        }),
        new("shortcut listener starts, answers and stops", async () =>
        {
            var hook = new ShortcutHook(HotkeyBinding.Default, () => false);
            Require(hook.IsRegistered, "the listener did not start");
            hook.EnsureFirstInHookChain();
            await hook.WaitForShortcutReleaseAsync();
            hook.Dispose();
            Require(!hook.IsRegistered, "the listener did not stop");
        })
    ];

    private static void Require(bool condition, string message) => Checks.True(condition, message);
}
