// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Moniswitch.Core;

namespace Moniswitch.App;

public sealed partial class CanvasPage : SettingsPage
{
    private readonly ILanCanvas _canvas;
    private string _target;
    private bool _showsDetails;
    private bool _isBusy;

    public CanvasPage(SettingsController settings, ILanCanvas canvas) : base(settings)
    {
        _canvas = canvas;
        InitializeComponent();
        var saved = Current.LanCanvas;
        _target = saved.DisplayTarget;
        Host.Text = saved.LinuxHost;
        User.Text = saved.LinuxUser;
        KeyPath.Text = saved.SshKeyPath;
        Moonlight.Text = saved.MoonlightExecutablePath ?? canvas.FindMoonlight() ?? "";
        Frames.Value = Math.Clamp(saved.FramesPerSecond, 30, 120);
        Rate.Value = Math.Clamp(saved.BitrateKbps / 1000, 10, 150);

        Target.SelectionChanged += (_, _) =>
        {
            if (!IsRendering && Target.SelectedItem is CanvasTarget chosen)
            {
                _target = chosen.Key;
                Refresh();
            }
        };
        BrowseKey.Click += async (_, _) => await Shared.PickAsync(KeyPath, "Choose your private SSH key");
        BrowseMoonlight.Click += async (_, _) => await Shared.PickAsync(Moonlight, "Choose Moonlight.exe",
            new FilePickerFileType("Moonlight") { Patterns = ["*.exe"] });
        Details.Click += (_, _) =>
        {
            _showsDetails = !_showsDetails;
            Refresh();
        };
        Start.Click += async (_, _) => await (_canvas.IsRunning
            ? RunAsync(_canvas.StopAsync, save: false)
            : RunAsync(_canvas.StartAsync));
        StopLinux.Click += async (_, _) => await RunAsync(_canvas.StopAsync, save: false);
        Pair.Click += async (_, _) => await RunAsync(_canvas.PairAsync);
        Firewall.Click += async (_, _) => await RunAsync(async () =>
        {
            var rules = await _canvas.GetFirewallRulesAsync();
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(rules);
                Firewall.Content = "Copied";
            }
        });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        _canvas.Changed += CanvasChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        _canvas.Changed -= CanvasChanged;
        base.OnDetachedFromVisualTree(args);
    }

    protected override void Render()
    {
        var targets = Desk.CanvasTargets;
        var chosen = CanvasTarget.Find(targets, _target);
        Shared.Fill(Target, targets, item => item == chosen);
        Size.Text = targets.Count == 0 ? "No screen was found yet."
            : chosen is null ? "The screen you chose is not connected."
            : $"{chosen.Bounds.Width} by {chosen.Bounds.Height} pixels";
        Start.Content = _canvas.IsRunning ? "Stop LAN Canvas" : "Start LAN Canvas";
        Start.IsEnabled = !_isBusy && (_canvas.IsRunning || chosen is not null);
        StopLinux.IsVisible = !_canvas.IsRunning && _canvas.CanStop;
        StopLinux.IsEnabled = !_isBusy;
        Pair.IsEnabled = !_isBusy && !_canvas.IsRunning && chosen is not null;
        Firewall.IsEnabled = !_isBusy;
        State.Text = $"LAN Canvas: {_canvas.Status}";
        _showsDetails &= Current.PrivacyView;
        Problem.Text = Desk.Private(Problem.Text);
        Details.IsVisible = Current.PrivacyView;
        Details.Content = _showsDetails ? "Hide details" : "Show details";
        Shared.Hide(Current.PrivacyView && !_showsDetails, Host, User, KeyPath, Moonlight);
    }

    private void CanvasChanged() => Dispatcher.UIThread.Post(Refresh);

    private async Task RunAsync(Func<Task> action, bool save = true)
    {
        _isBusy = true;
        Problem.Text = null;
        Firewall.Content = "Copy firewall rules";
        try
        {
            if (save)
            {
                Settings.SaveCanvas(new CanvasForm(_target, Host.Text ?? "", User.Text ?? "", KeyPath.Text ?? "",
                    Moonlight.Text ?? "", (int)(Frames.Value ?? 60), (int)(Rate.Value ?? 60)));
            }

            await action();
        }
        catch (Exception exception)
        {
            Problem.Text = Desk.Private(exception.Message);
        }
        finally
        {
            _isBusy = false;
            Refresh();
        }
    }
}
