// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Moniswitch.Core;

namespace Moniswitch.App;

public sealed partial class App : Application
{
    private TrayIcon? _tray;
    private string _trayState = "";
    private Notice? _seen;

    /// <summary>Set before start. Null while the previewer or a test runs the app without a computer behind it.</summary>
    internal static DeskController? Controller { get; set; }
    internal static SettingsController? Settings { get; set; }
    internal static ILanCanvas? Canvas { get; set; }
    internal static Pictures Pictures { get; set; } = new(() => null);

    /// <summary>True when the shortcut in the desktop's settings started the app.</summary>
    internal static bool SwapsAtStart { get; set; }

    /// <summary>True when the system started the app, so nobody is waiting for a window.</summary>
    internal static bool StartsHidden { get; set; }

    public MainWindow? Window { get; private set; }
    public SettingsWindow? SettingsWindow { get; private set; }
    internal TrayPanel? Panel { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Controller is { } desk)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Window = new MainWindow(desk, Pictures);
            Window.SettingsRequested += () => ShowSettings();
            Panel = new TrayPanel(desk, Pictures);
            Panel.OpenRequested += ShowWindow;
            Panel.SettingsRequested += () => ShowSettings();
            _tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Moniswitch/Assets/Moniswitch.ico"))),
                ToolTipText = "Moniswitch"
            };
            _tray.Clicked += (_, _) => Panel.Toggle();
            TrayIcon.SetIcons(this, [_tray]);
            desk.Changed += () =>
            {
                RenderTray(desk, desktop);
                ShowNews(desk);
            };
            if (Canvas is { } canvas)
            {
                canvas.Changed += () => Dispatcher.UIThread.Post(() => RenderTray(desk, desktop));
            }

            if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
            {
                // A click on the Mac's Dock icon. macOS does not start a second copy.
                activatable.Activated += (_, args) =>
                {
                    if (args.Kind == ActivationKind.Reopen)
                    {
                        ShowWindow();
                    }
                };
            }

            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                // This app holds the shortcut that brings the keyboard back, so
                // it stays up and says what happened.
                args.Handled = true;
                desk.Report($"Something went wrong in Moniswitch. {args.Exception.Message}");
            };
            RenderTray(desk, desktop);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += async (_, _) => await desk.TickAsync();
            timer.Start();
            desktop.Exit += (_, _) => { timer.Stop(); _tray.Dispose(); };

            if (!StartsHidden)
            {
                Window.Show();
            }

            _ = desk.RefreshAsync();
            if (SwapsAtStart)
            {
                // Waits for the scan.
                _ = desk.ToggleAsync();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void ShowWindow()
    {
        if (Window is null)
        {
            return;
        }

        Window.Show();
        if (Window.WindowState == WindowState.Minimized)
        {
            Window.WindowState = WindowState.Normal;
        }

        Window.Activate();
    }

    public void ShowSettings(SettingsSection section = SettingsSection.General)
    {
        if (Settings is null)
        {
            return;
        }

        if (SettingsWindow is null)
        {
            SettingsWindow = new SettingsWindow(Settings, Canvas);
            SettingsWindow.Closed += (_, _) => SettingsWindow = null;
        }

        SettingsWindow.Show(section);
    }

    // A failure in a hidden window would look like a shortcut that does nothing.
    private void ShowNews(DeskController desk)
    {
        if (desk.Notice is { IsUrgent: true } notice && !ReferenceEquals(notice, _seen) &&
            Window is { } window && (!window.IsVisible || window.WindowState == WindowState.Minimized))
        {
            ShowWindow();
        }

        _seen = desk.Notice;
    }

    private void RenderTray(DeskController desk, IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_tray is null)
        {
            return;
        }

        var shown = desk.Screens.FirstOrDefault(item => item.IsMain) is { Current: { } current } main
            ? $"Moniswitch: {main.Name} shows {current.Computer?.InSentence ?? current.InputName}"
            : "Moniswitch";
        // Windows cuts the text off at 127 characters.
        _tray.ToolTipText = shown.Length > 120 ? shown[..120] : shown;

        // Replacing an open menu closes it, so only do that when it would read differently.
        var entries = TrayMenu.Build(desk, Canvas, new TrayActions(ShowWindow, section => ShowSettings(section), () => Exit(desktop)));
        var state = TrayMenu.Describe(entries);
        if (state != _trayState)
        {
            _trayState = state;
            _tray.Menu = TrayMenu.ToNative(entries);
        }
    }

    private void Exit(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (Window is not null)
        {
            Window.MayClose = true;
        }

        desktop.Shutdown();
    }
}
