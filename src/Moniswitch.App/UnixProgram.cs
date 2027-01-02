// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Threading;
using Moniswitch.Core;
using Moniswitch.Unix;
using Moniswitch.Unix.Sending;

namespace Moniswitch.App;

/// <summary>Moniswitch on Linux and Mac.</summary>
internal static class UnixProgram
{
    public static int Run(string[] args)
    {
        try
        {
            return Start(args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Moniswitch: {exception.Message}");
            return 1;
        }
    }

    private static int Start(string[] args)
    {
        var word = args.Contains($"--{SingleInstance.Swap}") ? SingleInstance.Swap : SingleInstance.Show;
        var folder = Path.Combine(SettingsStore.DefaultDirectory, "run");
        using var instance = SingleInstance.TryAcquire(folder);
        if (instance is null)
        {
            if (SingleInstance.Send(folder, word))
            {
                return 0;
            }

            Console.Error.WriteLine("Moniswitch is already running, but it does not answer.");
            return 1;
        }

        // The first thread to ask for the dispatcher becomes the interface thread.
        _ = Dispatcher.UIThread;
        var store = new SettingsStore();
        IMonitorTool tool = OperatingSystem.IsMacOS()
            ? new M1ddc(Commands.RunAsync)
            : new Ddcutil(Commands.RunAsync, Ddcutil.CheckAccess);
        using var monitors = new ToolMonitorService(tool, FindScreens);
        ICapture capture = OperatingSystem.IsMacOS()
            ? new MacCapture(async action => await Dispatcher.UIThread.InvokeAsync(action))
            : HelperCapture.ForThisComputer();
        using var link = new SendLink(store, capture, Path.Combine(SettingsStore.DefaultDirectory, "tls", "moniswitch.pem"),
            Socket.OSSupportsIPv6 ? IPAddress.IPv6Any : IPAddress.Any);
        var coordinator = new SwitchCoordinator(monitors, store, link, link);
        var desk = new DeskController(monitors, store, link, coordinator,
            new DeskFeatures(ListensForShortcut: false, UsesDeskflow: false));
        var system = UnixSystem.ForThisComputer(Environment.ProcessPath!, () => link.Pin);
        link.Pressed += () => Dispatcher.UIThread.Post(() => _ = desk.PressShortcutAsync());
        link.Interrupted += text => Dispatcher.UIThread.Post(() => desk.Report(text, isUrgent: false));
        link.Changed += () => Dispatcher.UIThread.Post(desk.ShowLink);
        if (store.Current.InputSharing.Enabled)
        {
            link.EnsureStarted();
        }

        App.Controller = desk;
        App.Settings = new SettingsController(desk, store, coordinator, link, link, system, link);
        App.Settings.RestoreStartup();
        App.SwapsAtStart = word == SingleInstance.Swap;
        App.StartsHidden = App.SwapsAtStart || args.Contains(Autostart.BackgroundArgument);
        instance.Listen(heard => Dispatcher.UIThread.Post(() =>
        {
            if (heard == SingleInstance.Swap)
            {
                _ = desk.ToggleAsync();
            }
            else
            {
                (Application.Current as App)?.ShowWindow();
            }
        }));
        return Program.BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static IReadOnlyList<ScreenPlace> FindScreens() =>
        (Application.Current as App)?.Window?.Screens.All.Select(item => new ScreenPlace(
            item.DisplayName ?? "",
            new Rectangle(item.Bounds.X, item.Bounds.Y, item.Bounds.Width, item.Bounds.Height),
            item.IsPrimary)).ToArray() ?? [];
}
