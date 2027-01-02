// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using Avalonia.Threading;
using Moniswitch.Core;

namespace Moniswitch.App;

public sealed partial class MainWindow : Window
{
    private readonly DeskController _desk;
    private readonly Pictures _pictures;

    public MainWindow(DeskController desk, Pictures pictures)
    {
        _desk = desk;
        _pictures = pictures;
        InitializeComponent();

        Desk.SwitchRequested += (monitor, input) => _ = _desk.SwitchAsync(monitor, input);
        Desk.MatchRequested += (monitor, input, computer) => _desk.Match(monitor, input, computer, Shared.MonitorUnder(this, _desk));
        Desk.MainRequested += _desk.UseAsMain;
        Settings.Click += (_, _) => SettingsRequested?.Invoke();
        Scan.Click += (_, _) => _ = _desk.RefreshAsync();
        Retry.Click += (_, _) => _ = _desk.RetryAsync();
        Dismiss.Click += (_, _) => _desk.Dismiss();
        MoveAll.Click += (_, _) =>
        {
            if (_desk.MoveAllTarget is { } target)
            {
                _ = _desk.MoveAllAsync(target.Id);
            }
        };
        _desk.Changed += Render;
        Render();
    }

    public event Action? SettingsRequested;

    /// <summary>Set when Moniswitch exits. Otherwise closing the window leaves it in the tray.</summary>
    public bool MayClose { get; set; }

    protected override void OnOpened(EventArgs args)
    {
        base.OnOpened(args);
        _ = LoadPicturesAsync();
    }

    protected override void OnClosing(WindowClosingEventArgs args)
    {
        if (!MayClose && args.CloseReason == WindowCloseReason.WindowClosing)
        {
            args.Cancel = true;
            Hide();
        }

        base.OnClosing(args);
    }

    protected override void OnClosed(EventArgs args)
    {
        _desk.Changed -= Render;
        base.OnClosed(args);
    }

    private async Task LoadPicturesAsync()
    {
        if (await _pictures.LoadAsync())
        {
            Render();
        }
    }

    private void Render()
    {
        Dispatcher.UIThread.VerifyAccess();
        var settings = _desk.Store.Current;
        var screens = _desk.Screens;
        var idle = !_desk.IsSwitching && !_desk.IsScanning;

        Heading.Text = _desk.IsSwitching ? "Switching"
            : screens.Any(item => item.Answers) ? "Click a screen to change its computer"
            : "Your desk";
        Scan.IsEnabled = idle;
        MoveAll.IsVisible = _desk.MoveAllTarget is not null;
        MoveAll.IsEnabled = idle;
        if (_desk.MoveAllTarget is { } target)
        {
            MoveAll.Content = $"Move everything to {target.InSentence}";
        }

        Message.Text = _desk.Notice?.Text;
        Retry.IsVisible = _desk.Notice is { CanRetry: true };
        Dismiss.IsVisible = _desk.Notice is not null;

        Empty.IsVisible = screens.Count == 0;
        (EmptyTitle.Text, EmptyText.Text) = _desk.HasScanned && !_desk.IsScanning
            ? ("No monitor was found", "Check that a monitor is plugged in and awake, then scan again. Laptop screens cannot change computer.")
            : ("Looking for your monitors", "This takes a few seconds, because each monitor is asked what it can do.");
        Desk.Show(screens, settings, _pictures, idle);
        RenderFooter(settings, screens);
    }

    private void RenderFooter(AppSettings settings, IReadOnlyList<ScreenModel> screens)
    {
        var holder = _desk.Keyboard == KeyboardPlace.There ? settings.OtherComputer : settings.ThisComputer;
        KeyboardThumb.IsVisible = _desk.KnowsKeyboard;
        KeyboardThumb.Background = _pictures.For(holder);
        KeyboardText.Text = _desk.KeyboardSentence;

        var main = screens.FirstOrDefault(item => item.IsMain);
        Shortcut.IsVisible = main is not null && _desk.Features.ListensForShortcut;
        ShortcutText.Text = settings.InputSharing.Enabled ? $"swaps {main?.Name} and the keyboard" : $"swaps {main?.Name}";
        Shared.ShowKeys(Keys, settings.Hotkey.ToBinding());
    }
}
