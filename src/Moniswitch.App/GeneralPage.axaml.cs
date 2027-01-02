// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Moniswitch.Core;

namespace Moniswitch.App;

public sealed partial class GeneralPage : SettingsPage
{
    private sealed record ScreenItem(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    private Window? _window;

    /// <summary>A screen chosen here that has not been saved, because its cables were refused.</summary>
    private (string Id, byte Here, byte There)? _draft;

    /// <summary>The pair the two boxes showed last.</summary>
    private (byte? Here, byte? There) _shown;

    public GeneralPage(SettingsController settings) : base(settings)
    {
        InitializeComponent();
        DesktopListens.IsVisible = ShortcutHelp.IsVisible = !Desk.Features.ListensForShortcut;
        ShortcutLabel.Text = Desk.Features.ListensForShortcut ? "Shortcut" : "Shortcut to come back";
        SwapCommand.Text = settings.System.SwapCommand;
        CopyCommand.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(SwapCommand.Text);
                CopyCommand.Content = "Copied";
            }
        };
        Startup.Content = settings.System.StartupLabel;
        Record.Click += (_, _) => SetRecording(!Desk.IsRecordingShortcut);
        Record.AddHandler(KeyDownEvent, RecordKey, RoutingStrategies.Tunnel);
        Record.LostFocus += (_, _) => SetRecording(false);
        MainScreen.SelectionChanged += (_, _) => ChooseScreen();
        Here.SelectionChanged += (_, _) => ChooseCable(Here, There);
        There.SelectionChanged += (_, _) => ChooseCable(There, Here);
        foreach (var box in new[] { ThisName, OtherName })
        {
            box.LostFocus += (_, _) => SaveName(box);
            box.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    SaveName(box);
                }
            };
        }

        Startup.IsCheckedChanged += (_, _) => Choose(() => Settings.SetStartup(Startup.IsChecked == true));
        Private.IsCheckedChanged += (_, _) => Choose(() => Settings.SetPrivateView(Private.IsChecked == true));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.Deactivated += StopRecording;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        // Left on, the shortcut would stay dead after this window closes.
        SetRecording(false);
        if (_window is not null)
        {
            _window.Deactivated -= StopRecording;
        }

        base.OnDetachedFromVisualTree(args);
    }

    protected override void Render()
    {
        var settings = Current;
        MoniswitchListens.IsVisible = Desk.Features.ListensForShortcut || settings.InputSharing.Enabled;
        Shared.ShowKeys(ShortcutKeys, settings.Hotkey.ToBinding());

        var screens = Desk.Screens.Where(item => item.Answers && item.Choices.Count > 1).ToArray();
        var id = _draft?.Id ?? settings.QuickToggleMonitorId;
        Shared.Fill(MainScreen, [.. screens.Select(item => new ScreenItem(item.Id, item.Name))], item => item.Id == id);
        MainHelp.Text = screens.Length == 0 ? "No monitor that can change computer was found. Scan again in the main window."
            : MainScreen.SelectedIndex < 0 ? "The main screen is not answering. Wake it and scan again, or choose another one."
            : settings.InputSharing.Enabled ? "The shortcut swaps this screen, and your keyboard goes with it."
            : "The shortcut swaps this screen.";
        HereLabel.Text = $"Cable to {settings.ThisComputer.InSentence}";
        ThereLabel.Text = $"Cable to {settings.OtherComputer.InSentence}";
        var main = screens.FirstOrDefault(item => item.Id == id);
        Cables.IsVisible = main is not null;
        if (main is not null)
        {
            _shown = _draft is { } draft ? (draft.Here, draft.There) : (settings.QuickToggleInputA, settings.QuickToggleInputB);
            ShowCables(main, _shown.Here, _shown.There);
        }

        MainScreen.IsEnabled = Here.IsEnabled = There.IsEnabled = !Desk.IsSwitching;

        Shared.SetText(ThisName, settings.ThisComputer.Name);
        Shared.SetText(OtherName, settings.OtherComputer.Name);
        Startup.IsChecked = settings.InputSharing.StartWithWindows;
        Startup.IsEnabled = Settings.System.StartupProblem is null;
        StartupHelp.Text = Settings.System.StartupProblem ?? "Opens in the tray, without a window.";
        Private.IsChecked = settings.PrivacyView;
        // The folder can hold the name of the account.
        Shared.Hide(settings.PrivacyView, SwapCommand);
    }

    private void Choose(Action save)
    {
        if (!IsRendering)
        {
            save();
        }
    }

    private void ShowCables(ScreenModel screen, byte? here, byte? there)
    {
        InputSource[] inputs = [.. screen.Choices.Select(item => new InputSource(item.Input, item.InputName)).OrderBy(item => item.Name)];
        Shared.Fill(Here, inputs, item => item.Code == here);
        Shared.Fill(There, inputs, item => item.Code == there);
    }

    private void ChooseScreen() => Choose(() =>
    {
        if (MainScreen.SelectedItem is not ScreenItem chosen || Settings.SuggestCables(chosen.Id) is not { } cables)
        {
            return;
        }

        SaveMain(chosen.Id, cables.Here, cables.There);
    });

    private void ChooseCable(ComboBox changed, ComboBox other) => Choose(() =>
    {
        if (changed.SelectedItem is not InputSource picked || other.SelectedItem is not InputSource kept)
        {
            return;
        }

        // Taking the other computer's cable means the two are swapped.
        var second = picked.Code != kept.Code ? kept.Code
            : changed == Here ? _shown.Here : _shown.There;
        if (second is { } value && value != picked.Code)
        {
            SaveMain(_draft?.Id ?? Current.QuickToggleMonitorId!,
                changed == Here ? picked.Code : value, changed == Here ? value : picked.Code);
        }
    });

    private void SaveMain(string id, byte here, byte there)
    {
        var problem = Settings.SetMainScreen(id, here, there, Shared.MonitorUnder(_window, Desk));
        MainProblem.Text = problem;
        // A refused screen stays on show, so its cables can be put right.
        _draft = problem is null || id == Current.QuickToggleMonitorId ? null : (id, here, there);
        Refresh();
    }

    private void SaveName(TextBox box)
    {
        var computer = box == ThisName ? Current.ThisComputer : Current.OtherComputer;
        if (box.Text?.Trim() != computer.Name)
        {
            NameProblem.Text = Settings.RenameComputer(computer.Id, box.Text ?? "");
        }
        else
        {
            NameProblem.Text = null;
        }
    }

    private void StopRecording(object? sender, EventArgs args) => SetRecording(false);

    private void SetRecording(bool recording)
    {
        if (Desk.IsRecordingShortcut == recording)
        {
            return;
        }

        Desk.IsRecordingShortcut = recording;
        Record.Content = recording ? "Press the new keys, or Esc" : "Change shortcut";
        ShortcutProblem.Text = null;
        if (recording)
        {
            Record.Focus();
        }
    }

    private void RecordKey(object? sender, KeyEventArgs args)
    {
        if (!Desk.IsRecordingShortcut)
        {
            return;
        }

        args.Handled = true;
        if (Shared.IsModifier(args.Key))
        {
            return;
        }

        if (args is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            SetRecording(false);
            return;
        }

        if (Settings.SetShortcut(Shared.ToKeys(args.Key, args.KeyModifiers)) is { } problem)
        {
            ShortcutProblem.Text = problem;
        }
        else
        {
            SetRecording(false);
        }
    }
}
