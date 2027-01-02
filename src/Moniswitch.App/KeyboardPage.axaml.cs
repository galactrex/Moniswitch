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

    /// <summary>The computer on show. Another one can ask in the moment before the click.</summary>
    private Applicant? _asking;

    public KeyboardPage(SettingsController settings) : base(settings)
    {
        InitializeComponent();
        var usesDeskflow = Desk.Features.UsesDeskflow;
        Names.IsVisible = Program.IsVisible = usesDeskflow;
        How.Text = usesDeskflow
            ? "Moniswitch runs Deskflow, a separate free program, to carry your typing over your network."
            : "Your typing goes over your network, encrypted. The other computer needs a receiver, such as the free Deskflow. The setup guide on GitHub explains it.";
        var sharing = Current.InputSharing;
        Linux.IsChecked = sharing.RemotePlatform == RemotePlatform.Linux;
        Mac.IsChecked = sharing.RemotePlatform == RemotePlatform.MacOS;
        Windows.IsChecked = sharing.RemotePlatform == RemotePlatform.Windows;
        CtrlIsCommand.IsChecked = sharing.MacPcShortcuts;
        ShowCommandChoice();
        ThisName.Text = sharing.WindowsScreenName;
        OtherName.Text = sharing.LinuxScreenName;
        Deskflow.Text = sharing.DeskflowExecutablePath ?? Settings.System.FindDeskflow() ?? "";

        foreach (var choice in new[] { Linux, Mac, Windows })
        {
            choice.IsCheckedChanged += (_, _) => ChangePlatform(choice);
        }

        Allow.Click += (_, _) =>
        {
            if (_asking is { } asking)
            {
                Settings.Allow(asking);
            }
        };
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

    private RemotePlatform Platform => Mac.IsChecked == true ? RemotePlatform.MacOS
        : Windows.IsChecked == true ? RemotePlatform.Windows
        : RemotePlatform.Linux;

    protected override void Render()
    {
        var isOn = Current.InputSharing.Enabled;
        State.Text = isOn ? Desk.KeyboardSentence : "Sharing is off. Your keyboard and mouse stay on this computer.";
        Save.Content = isOn ? "Save and restart" : "Turn on sharing";
        TurnOff.IsVisible = isOn;
        Save.IsEnabled = TurnOff.IsEnabled = !_isBusy && !Desk.IsSwitching;
        _asking = Settings.Applicant;
        Asking.IsVisible = _asking is not null;
        AskingTitle.Text = $"{(Current.PrivacyView ? "A computer" : _asking?.Name)} wants your keyboard and mouse";
        AskingPin.Text = $"Its pin: {_asking?.Pin}";
        _showsDetails &= Current.PrivacyView;
        Problem.Text = Desk.Private(Problem.Text);
        Details.IsVisible = Current.PrivacyView && Desk.Features.UsesDeskflow;
        Details.Content = _showsDetails ? "Hide details" : "Show details";
        Shared.Hide(Current.PrivacyView && !_showsDetails, ThisName, OtherName, Deskflow);
    }

    private void ShowCommandChoice()
    {
        // Only between a Mac and something else do the two keys differ.
        var isMac = OperatingSystem.IsMacOS();
        CtrlIsCommand.IsVisible = isMac != (Platform == RemotePlatform.MacOS);
        CtrlIsCommand.Content = isMac ? "Command works as Ctrl on the other computer" : "Ctrl works as Command on the Mac";
    }

    private void ChangePlatform(RadioButton choice)
    {
        if (choice.IsChecked != true)
        {
            return;
        }

        ShowCommandChoice();
        // A name nobody chose follows the system. A chosen one stays.
        if (string.IsNullOrWhiteSpace(OtherName.Text) ||
            Enum.GetValues<RemotePlatform>().Any(item => OtherName.Text == RemotePlatformText.DefaultScreenName(item)))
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
