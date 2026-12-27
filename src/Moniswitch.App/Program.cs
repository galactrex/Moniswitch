// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Threading;
using Moniswitch.Core;
using Moniswitch.Windows;

namespace Moniswitch.App;

internal static class Program
{
    // The same names as 0.2.0. Two copies would both hold the keyboard shortcut.
    private const string InstanceName = @"Local\Moniswitch-9D8D2D0B-03AA-4E2B-92DA-97CA426149EC";
    private const string ActivationEventName = @"Local\Moniswitch-Activate-9D8D2D0B-03AA-4E2B-92DA-97CA426149EC";

    [STAThread]
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("This Moniswitch build runs on Windows only.");
            return 1;
        }

        try
        {
            return RunOnWindows(args);
        }
        catch (Exception exception)
        {
            MessageBox.ShowError(exception.Message);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();

    [SupportedOSPlatform("windows")]
    private static int RunOnWindows(string[] args)
    {
        using var instance = new Mutex(initiallyOwned: true, InstanceName, out var isFirst);
        using var activation = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
        if (!isFirst)
        {
            activation.Set();
            return 0;
        }

        // The first thread to ask for the dispatcher becomes the interface thread.
        // Without this the shortcut or a second copy could claim it from a pool thread.
        _ = Dispatcher.UIThread;

        // Until this app replaces 0.2.0 it works on a copy of the settings, so
        // going back to 0.2.0 always finds them as they were.
        var original = SettingsStore.DefaultDirectory;
        var store = new SettingsStore(CopySettings(original));
        using var monitors = new MonitorService();
        // Before the link and the shortcut, so on exit those are let go first.
        using var canvas = new LanCanvas(store, monitors);
        using var link = new DeskflowLink(store, original);
        using var shortcut = new ShortcutHook(store.Current.Hotkey.ToBinding(), () => link.IsRemoteActive);
        var coordinator = new SwitchCoordinator(monitors, store, link, shortcut);
        var desk = new DeskController(monitors, store, link, coordinator);
        // 0.2.0 and this app would write the same start-up entry.
        var system = new WindowsSystem(original, "Moniswitch 0.2.0 keeps this setting until this version replaces it.");
        system.SetStartup(store.Current.InputSharing.StartWithWindows);
        shortcut.Pressed += () => Dispatcher.UIThread.Post(() => _ = desk.PressShortcutAsync());
        if (store.Current.InputSharing.Enabled)
        {
            link.EnsureStarted();
        }

        if (!shortcut.IsRegistered)
        {
            desk.Report("The shortcut does not work, because Windows refused it. Close other keyboard tools and start Moniswitch again.");
        }

        App.Controller = desk;
        App.Settings = new SettingsController(desk, store, coordinator, link, shortcut, system);
        App.Canvas = canvas;
        App.StartsHidden = args.Contains(StartupRegistration.BackgroundArgument);
        App.Pictures = new Pictures(Wallpaper.TryGetPath);
        var registration = ThreadPool.RegisterWaitForSingleObject(
            activation,
            (_, _) => Dispatcher.UIThread.Post(() => (Application.Current as App)?.ShowWindow()),
            null, Timeout.Infinite, executeOnlyOnce: false);
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            registration.Unregister(null);
        }
    }

    private static string CopySettings(string original)
    {
        var folder = Path.Combine(Path.GetDirectoryName(original)!, "Moniswitch-preview");
        var from = Path.Combine(original, "settings.json");
        var to = Path.Combine(folder, "settings.json");
        if (File.Exists(from) && !File.Exists(to))
        {
            Directory.CreateDirectory(folder);
            File.Copy(from, to);
        }

        return folder;
    }
}
