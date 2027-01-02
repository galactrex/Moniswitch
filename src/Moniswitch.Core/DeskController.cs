// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics.CodeAnalysis;

namespace Moniswitch.Core;

public enum KeyboardPlace
{
    /// <summary>Sharing is off, so the keyboard stays where it is plugged in.</summary>
    NotShared,
    Here,
    There,

    /// <summary>Sharing is on, but the other computer has not connected.</summary>
    Waiting,
    Broken
}

/// <param name="IsUrgent">False when the switch probably worked, so nobody has to be interrupted.</param>
public sealed record Notice(string Text, bool CanRetry, bool IsUrgent = true);

/// <summary>What the window and the tray show, and everything a person can ask for there.</summary>
public sealed class DeskController(
    IMonitorControl monitors, SettingsStore store, IInputLink link, SwitchCoordinator coordinator,
    DeskFeatures? features = null)
{
    private IReadOnlyDictionary<string, byte>? _last;
    private Task _scan = Task.CompletedTask;
    private KeyboardPlace _shownPlace;
    private bool _hasRead;

    /// <summary>Raised on the thread that made the call.</summary>
    public event Action? Changed;

    public SettingsStore Store => store;
    public DeskFeatures Features { get; } = features ?? new DeskFeatures();
    public bool HasScanned { get; private set; }
    public bool IsScanning { get; private set; }
    public bool IsSwitching { get; private set; }
    public Notice? Notice { get; private set; } = store.Notice is { } text ? new Notice(text, false) : null;
    public IReadOnlyList<ScreenModel> Screens => DeskModel.Build(monitors.Monitors, store.Current);
    public IReadOnlyList<CanvasTarget> CanvasTargets => CanvasTarget.From(monitors.Monitors, store.Current);

    public KeyboardPlace Keyboard =>
        !store.Current.InputSharing.Enabled ? KeyboardPlace.NotShared
        : link.Problem is not null ? KeyboardPlace.Broken
        : !link.IsClientStable ? KeyboardPlace.Waiting
        : link.IsRemoteActive ? KeyboardPlace.There
        : KeyboardPlace.Here;

    /// <summary>False on a computer that may be receiving the keyboard, because it cannot tell who has it.</summary>
    public bool KnowsKeyboard => Features.UsesDeskflow || store.Current.InputSharing.Enabled;

    public string KeyboardSentence => Keyboard switch
    {
        // The other computer may hold the keyboard, and this one cannot tell.
        KeyboardPlace.NotShared when !KnowsKeyboard =>
            "From here only the picture moves. Your keyboard and mouse stay where they are.",
        KeyboardPlace.NotShared => "Your keyboard and mouse stay on this computer.",
        KeyboardPlace.Broken => $"Your keyboard cannot move. {Private(link.Problem)}.",
        KeyboardPlace.Waiting => $"Your keyboard and mouse are here. {store.Current.OtherComputer.Name} is not connected.",
        KeyboardPlace.There => $"Your keyboard and mouse are on {store.Current.OtherComputer.InSentence}.",
        _ => $"Your keyboard and mouse are on {store.Current.ThisComputer.InSentence}."
    };

    /// <summary>True while someone presses keys to choose a new shortcut, which must not switch anything.</summary>
    public bool IsRecordingShortcut { get; set; }

    /// <summary>The computer "move everything" goes to, or null when it would change nothing.</summary>
    public Computer? MoveAllTarget
    {
        get
        {
            var screens = Screens.Where(item => item.Answers).ToArray();
            var main = screens.FirstOrDefault(item => item.IsMain);
            var settings = store.Current;
            var preferred = main?.Current?.Computer is { IsThis: false } ? settings.ThisComputer : settings.OtherComputer;
            var second = preferred.IsThis ? settings.OtherComputer : settings.ThisComputer;
            return new[] { preferred, second }.FirstOrDefault(computer =>
                // The keyboard only leaves together with the main screen.
                (computer.IsThis || !settings.InputSharing.Enabled || main is not null) &&
                screens.Any(screen => screen.Choices.Any(item => item.Computer?.Id == computer.Id && !item.IsCurrent)));
        }
    }

    public Task RefreshAsync() => IsScanning || IsSwitching ? Task.CompletedTask : _scan = ScanAsync();

    private async Task ScanAsync()
    {
        IsScanning = true;
        Notice = HasScanned ? null : Notice;
        try
        {
            Changed?.Invoke();
            await monitors.RefreshAsync();
            var settings = store.Current;
            if (settings.FollowMonitors([.. monitors.Monitors.Select(item => item.Id)]))
            {
                store.KeepCopy("settings.before-monitor-change.json");
                Save();
            }

            if (MainMonitor.FillDefaults(settings, monitors.Monitors, monitors.PrimaryBounds))
            {
                Save();
            }

            if (!_hasRead)
            {
                _hasRead = true;
                coordinator.TrustRoute(true);
            }
        }
        catch (Exception exception)
        {
            Notice = new Notice($"The monitors could not be read. {Private(exception.Message)}", CanRetry: false);
        }
        finally
        {
            HasScanned = true;
            IsScanning = false;
            Changed?.Invoke();
        }
    }

    public Task SwitchAsync(string monitorId, byte input) => RunAsync(() => coordinator.SwitchAsync(monitorId, input));
    public Task PressShortcutAsync() => IsRecordingShortcut ? Task.CompletedTask : ToggleAsync();
    public Task ToggleAsync() => RunAsync(coordinator.ToggleAsync);
    public Task MoveAllAsync(string computerId) => RunAsync(() => coordinator.MoveAllToAsync(computerId));
    public Task ApplyAsync(SwitchProfile profile) => RunAsync(() => coordinator.SwitchAsync(profile.Assignments));
    public Task RetryAsync() => _last is { } last ? RunAsync(() => coordinator.SwitchAsync(last)) : Task.CompletedTask;

    public void Dismiss()
    {
        Notice = null;
        Changed?.Invoke();
    }

    /// <summary>Shows something the person should know that did not come from a switch.</summary>
    public void Report(string text, bool isUrgent = true)
    {
        Notice = new Notice(Private(text), CanRetry: false, isUrgent);
        Changed?.Invoke();
    }

    /// <summary>The keyboard link has news, such as a computer that wants to be let in.</summary>
    public void ShowLink() => Changed?.Invoke();

    /// <summary>A message as private view allows it: no models, names, addresses or folders.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public string? Private(string? text) =>
        text is null || !store.Current.PrivacyView ? text : PrivateText.Hide(Shown(text)!, store.Current.LanCanvas);

    /// <summary>Hides what a message already on screen gives away.</summary>
    internal void HideNoticeDetails()
    {
        if (Notice is { } notice && Private(notice.Text) is var text && text != notice.Text)
        {
            Notice = notice with { Text = text };
        }
    }

    /// <summary>Saves the settings and shows them everywhere.</summary>
    public void Commit()
    {
        Save();
        Changed?.Invoke();
    }

    /// <summary>Says which computer a cable belongs to. Switches nothing.</summary>
    /// <param name="windowMonitorId">
    /// The monitor this app's window is on. Whoever reads it there is looking at this computer.
    /// </param>
    public void Match(string monitorId, byte input, string? computerId, string? windowMonitorId)
    {
        if (RefuseWhileSwitching())
        {
            return;
        }

        var settings = store.Current;
        var shown = monitors.Monitors.FirstOrDefault(item => item.Id == monitorId)?.CurrentInput;
        if (monitorId == windowMonitorId && computerId is not null && shown is not null &&
            (input == shown) != (computerId == settings.ThisComputer.Id))
        {
            var self = settings.ThisComputer.InSentence;
            Report($"You are looking at {self} on {InputSourceCatalog.NameOf(shown.Value)}, " +
                   $"so that is the cable of {self} on this screen.");
            return;
        }

        if (monitorId == settings.QuickToggleMonitorId)
        {
            coordinator.TrustRoute(false);
        }

        settings.SetOwner(monitorId, input, computerId);
        Notice = null;
        Save();
        Changed?.Invoke();
    }

    /// <summary>Makes a monitor the one the shortcut swaps and the keyboard follows.</summary>
    public void UseAsMain(string monitorId)
    {
        var settings = store.Current;
        if (settings.QuickToggleMonitorId == monitorId || RefuseWhileSwitching())
        {
            return;
        }

        byte? InputOf(Computer computer) => settings.InputOwners
            .FirstOrDefault(item => item.MonitorId == monitorId && item.ComputerId == computer.Id)?.Input;
        (byte Here, byte There)? cables =
            InputOf(settings.ThisComputer) is { } mine && InputOf(settings.OtherComputer) is { } theirs ? (mine, theirs)
            // A wrong guess costs nothing while the keyboard stays here.
            : settings.InputSharing.Enabled ? null
            : SuggestCables(monitorId);
        if (cables is not var (here, there))
        {
            Notice = new Notice("Match both computers to a cable on that screen first. " +
                                "Right-click a cable to say whose it is.", CanRetry: false);
        }
        else
        {
            coordinator.TrustRoute(false);
            settings.QuickToggleMonitorId = monitorId;
            settings.QuickToggleInputA = here;
            settings.QuickToggleInputB = there;
            Notice = null;
            Save();
        }

        Changed?.Invoke();
    }

    /// <summary>The two cables to offer for a screen: the matched ones, or else the best guess.</summary>
    public (byte Here, byte There)? SuggestCables(string monitorId)
    {
        if (Screens.FirstOrDefault(item => item.Id == monitorId) is not { Choices.Count: > 1 } screen)
        {
            return null;
        }

        var settings = store.Current;
        byte? Matched(Computer computer) => screen.Choices.FirstOrDefault(item => item.Computer?.Id == computer.Id)?.Input;
        var there = Matched(settings.OtherComputer);
        var here = Matched(settings.ThisComputer)
            ?? (screen.Current is { } current && current.Input != there ? current.Input : (byte?)null)
            ?? screen.Choices.First(item => item.Input != there).Input;
        return (here, there ?? InputSourceCatalog.AlternativeTo(
            screen.Choices.Select(item => new InputSource(item.Input, item.InputName)), here)!.Value);
    }

    internal const string WaitForSwitch = "Wait until the switch is finished, then try again.";

    // The switch reads which screen the keyboard follows. Changing that halfway
    // would move the picture and leave the keyboard.
    private bool RefuseWhileSwitching()
    {
        if (IsSwitching)
        {
            Report(WaitForSwitch);
        }

        return IsSwitching;
    }

    /// <summary>Called every second. Notices the other computer coming and going.</summary>
    public async Task TickAsync()
    {
        await coordinator.RecoverAsync();
        if (Keyboard is var place && place != _shownPlace)
        {
            _shownPlace = place;
            Changed?.Invoke();
        }
    }

    private async Task RunAsync(Func<Task<SwitchOutcome>> action)
    {
        // The shortcut works from the first second: it waits for the scan it needs.
        await _scan;
        if (IsSwitching || IsScanning)
        {
            return;
        }

        IsSwitching = true;
        Notice = null;
        try
        {
            Changed?.Invoke();
            var outcome = await action();
            _last = outcome.Asked;
            Notice = Describe(outcome);
        }
        finally
        {
            IsSwitching = false;
            Changed?.Invoke();
        }
    }

    private void Save()
    {
        try
        {
            store.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Notice = new Notice($"The settings could not be saved. {Private(exception.Message)}", CanRetry: false);
        }
    }

    private Notice? Describe(SwitchOutcome outcome) => outcome.State switch
    {
        SwitchState.NotConfirmed => new Notice(
            "The switch was sent, but the monitor did not confirm it. If the picture did not change, try again.", true, IsUrgent: false),
        SwitchState.Partly => new Notice($"{Private(Shown(outcome.Reason))} The other screens changed.", true),
        SwitchState.Failed => new Notice(Private(Shown(outcome.Reason)) ?? "The switch did not work.", outcome.Asked is not null),
        _ => null
    };

    // Messages from the monitor code use model names, which private view hides.
    private string? Shown(string? text) => monitors.Monitors.Zip(Screens).Aggregate(text, (result, pair) =>
        string.IsNullOrWhiteSpace(pair.First.Name) ? result : result?.Replace(pair.First.Name, pair.Second.Name));
}
