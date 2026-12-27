// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Moniswitch.Core;

namespace Moniswitch.App;

public sealed partial class KeyboardPage : SettingsPage
{
    private bool _showsDetails;
    private bool _isBusy;

    public KeyboardPage(SettingsController settings) : base(settings)
    {
        InitializeComponent();
        var sharing = Current.InputSharing;
        Linux.IsChecked = sharing.RemotePlatform == RemotePlatform.Linux;
        Mac.IsChecked = sharing.RemotePlatform == RemotePlatform.MacOS;
        CtrlIsCommand.IsChecked = sharing.MacPcShortcuts;
        CtrlIsCommand.IsVisible = Mac.IsChecked == true;
        ThisName.Text = sharing.WindowsScreenName;
        OtherName.Text = sharing.LinuxScreenName;
        Deskflow.Text = sharing.DeskflowExecutablePath ?? Settings.System.FindDeskflow() ?? "";

        Mac.IsCheckedChanged += (_, _) => ChangePlatform();
        Browse.Click += async (_, _) => await Shared.PickAsync(Deskflow, "Choose deskflow-core.exe",
            new FilePickerFileType("Deskflow") { Patterns = ["deskflow-core.exe"] });
        Save.Click += async (_, _) => await RunAsync(() => Settings.SaveLinkAsync(new LinkForm(
            Platform, ThisName.Text ?? "", OtherName.Text ?? "", Deskflow.Text ?? "", CtrlIsCommand.IsChecked == true)));
        TurnOff.Click += async (_, _) => await RunAsync(async () =>
        {
            await Settings.TurnOffLinkAsync();
            return null;
        });
        Details.Click += (_, _) =>
        {
            _showsDetails = !_showsDetails;
            Refresh();
        };
        CopyPin.Click += async (_, _) => await CopyPinAsync();
    }

    private RemotePlatform Platform => Mac.IsChecked == true ? RemotePlatform.MacOS : RemotePlatform.Linux;

    protected override void Render()
    {
        var isOn = Current.InputSharing.Enabled;
        State.Text = isOn ? Desk.KeyboardSentence : "Sharing is off. Your keyboard and mouse stay on this computer.";
        Save.Content = isOn ? "Save and restart" : "Turn on sharing";
        TurnOff.IsVisible = isOn;
        Save.IsEnabled = TurnOff.IsEnabled = !_isBusy && !Desk.IsSwitching;
        _showsDetails &= Current.PrivacyView;
        Problem.Text = Desk.Private(Problem.Text);
        Details.IsVisible = Current.PrivacyView;
        Details.Content = _showsDetails ? "Hide details" : "Show details";
        Shared.Hide(Current.PrivacyView && !_showsDetails, ThisName, OtherName, Deskflow);
    }

    private void ChangePlatform()
    {
        CtrlIsCommand.IsVisible = Mac.IsChecked == true;
        // A name nobody chose follows the system. A chosen one stays.
        var old = Platform == RemotePlatform.MacOS ? RemotePlatform.Linux : RemotePlatform.MacOS;
        if (string.IsNullOrWhiteSpace(OtherName.Text) || OtherName.Text == RemotePlatformText.DefaultScreenName(old))
        {
            OtherName.Text = RemotePlatformText.DefaultScreenName(Platform);
        }
    }

    private async Task RunAsync(Func<Task<string?>> action)
    {
        _isBusy = true;
        Problem.Text = null;
        Refresh();
        try
        {
            Problem.Text = Desk.Private(await action());
        }
        finally
        {
            _isBusy = false;
            Refresh();
        }
    }

    private async Task CopyPinAsync()
    {
        if (Settings.System.LinkPin is not { } pin)
        {
            PinState.Text = "Turn on sharing first. That creates the pin.";
        }
        else if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(pin);
            PinState.Text = "Copied.";
        }
    }
}
