// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Core;

public enum SwitchState
{
    Done,
    NotConfirmed,
    Partly,
    Failed,
    Busy
}

/// <param name="Changed">Ids of the monitors that were switched.</param>
/// <param name="Failed">Ids of the monitors that were not.</param>
/// <param name="Reason">What went wrong, in words for the person.</param>
/// <param name="Asked">The exact inputs asked for, so that trying again cannot mean something else.</param>
public sealed record SwitchOutcome(
    SwitchState State, IReadOnlyList<string> Changed, IReadOnlyList<string> Failed, string? Reason = null,
    IReadOnlyDictionary<string, byte>? Asked = null);

/// <summary>
/// Moves the keyboard and the screens in the one order that never leaves
/// someone looking at a computer they cannot control.
/// </summary>
public sealed class SwitchCoordinator(
    IMonitorControl monitors, SettingsStore store, IInputLink link, IShortcutGuard shortcut)
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(12);
    private readonly SemaphoreSlim _route = new(1, 1);
    private int _running;
    private bool _mayRecover;

    private AppSettings Settings => store.Current;
    public bool IsBusy => Volatile.Read(ref _running) != 0;

    public Task<SwitchOutcome> SwitchAsync(string monitorId, byte input) =>
        RunAsync(() => SwitchManyAsync(new Dictionary<string, byte> { [monitorId] = input }));

    public Task<SwitchOutcome> SwitchAsync(IReadOnlyDictionary<string, byte> inputs) =>
        RunAsync(() => SwitchManyAsync(inputs));

    /// <summary>
    /// Recovery may follow the main screen only while its two cables are known
    /// to be right: after a scan or a switch, and not after someone changed them.
    /// </summary>
    public void TrustRoute(bool trusted) => _mayRecover = trusted;

    /// <summary>Starts the keyboard link again with the settings as they are now, or leaves it stopped when it is off.</summary>
    public async Task RestartLinkAsync()
    {
        // The keyboard comes home and stays here: whoever changes this is here.
        _mayRecover = false;
        await _route.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                link.Stop();
                if (Settings.InputSharing.Enabled)
                {
                    link.EnsureStarted();
                }
            });
        }
        finally
        {
            _mayRecover = false;
            _route.Release();
        }
    }

    /// <summary>Shows one computer on every monitor whose cable to it is known.</summary>
    public Task<SwitchOutcome> MoveAllToAsync(string computerId) => RunAsync(() =>
    {
        var connected = monitors.Monitors.Where(item => item.DdcAvailable).Select(item => item.Id).ToHashSet();
        var inputs = Settings.InputOwners
            .Where(item => item.ComputerId == computerId && connected.Contains(item.MonitorId))
            .ToDictionary(item => item.MonitorId, item => item.Input);
        return inputs.Count == 0
            ? Task.FromResult(Stopped("No monitor has a cable matched to that computer yet."))
            : LeavesKeyboardBehind(inputs, everything: true)
                ? Task.FromResult(Stopped(KeyboardWouldStay))
                : SwitchManyAsync(inputs);
    });

    public Task<SwitchOutcome> ToggleAsync() => RunAsync(async () =>
    {
        if (Settings.QuickToggleInputA is not { } a || Settings.QuickToggleInputB is not { } b ||
            monitors.Monitors.FirstOrDefault(item => item.Id == Settings.QuickToggleMonitorId) is not { } main)
        {
            return Stopped("The main monitor is not answering. Wake it and scan again.");
        }

        var current = await monitors.ReadCurrentInputAsync(main.Id);
        return await SwitchManyAsync(new Dictionary<string, byte> { [main.Id] = current == a ? b : a });
    });

    /// <summary>
    /// Gives the keyboard back to the computer on the main monitor after its
    /// receiver reconnects. Never touches a monitor.
    /// </summary>
    public async Task RecoverAsync()
    {
        if (IsBusy || !_mayRecover || !Settings.InputSharing.Enabled || !await _route.WaitAsync(0))
        {
            return;
        }

        try
        {
            var shown = monitors.Monitors.FirstOrDefault(item => item.Id == Settings.QuickToggleMonitorId)?.CurrentInput;
            if (Settings.QuickToggleInputB is not { } remote || shown != remote ||
                !link.IsClientStable || !link.MayRecover || link.IsRemoteActive || !shortcut.IsRegistered)
            {
                return;
            }

            await shortcut.WaitForShortcutReleaseAsync();
            if (IsBusy)
            {
                return;
            }

            shortcut.EnsureFirstInHookChain();
            await link.SetInputTargetAsync(true);
            shortcut.EnsureFirstInHookChain();
        }
        catch (Exception)
        {
            // The receiver may still be saying hello, or Windows is locked and
            // refuses the signal. The next tick tries again. Nothing that goes
            // wrong here may end the app: it holds the way back.
        }
        finally
        {
            _route.Release();
        }
    }

    private async Task<SwitchOutcome> RunAsync(Func<Task<SwitchOutcome>> action)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            return new SwitchOutcome(SwitchState.Busy, [], []);
        }

        try
        {
            await _route.WaitAsync();
            try
            {
                return await action();
            }
            finally
            {
                _route.Release();
            }
        }
        catch (Exception exception)
        {
            return Stopped(exception.Message);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private static SwitchOutcome Stopped(string reason) => new(SwitchState.Failed, [], [], reason);

    private async Task<SwitchOutcome> SwitchManyAsync(IReadOnlyDictionary<string, byte> inputs)
    {
        // The main monitor goes first: it is the one that can find out that the
        // other computer is not there, and then nothing else should move.
        var ordered = inputs.OrderByDescending(item => item.Key == Settings.QuickToggleMonitorId).ToArray();
        if (ordered.Length > 1 && LeavesKeyboardBehind(inputs, everything: false))
        {
            return Stopped(KeyboardWouldStay) with { Asked = inputs };
        }

        // Coming home never waits for the other computer.
        var comesHome = ordered.Any(item =>
            item.Key == Settings.QuickToggleMonitorId && item.Value == Settings.QuickToggleInputA);
        if (!comesHome && GoesToOtherComputer(ordered))
        {
            if (!link.IsRunning)
            {
                link.EnsureStarted();
            }

            if (!await link.WaitForConnectedClientAsync(AnswerTimeout))
            {
                var why = link.Problem is { } problem
                    ? $"The keyboard cannot move, so nothing was changed. {problem}."
                    : $"{Settings.OtherComputer.Name} did not answer, so nothing was changed. " +
                      "Check that it is on and that its keyboard link is running.";
                return Stopped(why) with { Asked = inputs };
            }
        }

        var changed = new List<string>();
        var failed = new List<string>();
        var reasons = new List<string>();
        var confirmed = true;
        foreach (var (monitorId, input) in ordered)
        {
            try
            {
                confirmed &= MovesKeyboard(monitorId, input)
                    ? await SwitchWithKeyboardAsync(monitorId, input)
                    : await monitors.SwitchAsync(monitorId, input);
                changed.Add(monitorId);
            }
            catch (Exception exception)
            {
                failed.Add(monitorId);
                reasons.Add(exception.Message);
                if (MovesKeyboard(monitorId, input) && input == Settings.QuickToggleInputB)
                {
                    // The keyboard is still here, so the other screens stay too.
                    break;
                }
            }
        }

        var state = failed.Count == 0
            ? confirmed ? SwitchState.Done : SwitchState.NotConfirmed
            : changed.Count == 0 ? SwitchState.Failed : SwitchState.Partly;
        return new SwitchOutcome(state, changed, failed, reasons.Count == 0 ? null : string.Join(" ", reasons), inputs);
    }

    private const string KeyboardWouldStay =
        "The main screen is not answering, and your keyboard only moves together with it. Nothing was changed. " +
        "Wake that screen and scan again.";

    /// <summary>True when every screen could go to the other computer while the keyboard stays on this one.</summary>
    private bool LeavesKeyboardBehind(IReadOnlyDictionary<string, byte> inputs, bool everything)
    {
        if (!GoesToOtherComputer(inputs))
        {
            return false;
        }

        var main = Settings.QuickToggleMonitorId;
        return !monitors.Monitors.Any(item => item.Id == main && item.DdcAvailable) ||
               (everything && !inputs.ContainsKey(main!));
    }

    private bool MovesKeyboard(string monitorId, byte input) =>
        Settings.InputSharing.Enabled && monitorId == Settings.QuickToggleMonitorId &&
        (input == Settings.QuickToggleInputA || input == Settings.QuickToggleInputB);

    private bool GoesToOtherComputer(IEnumerable<KeyValuePair<string, byte>> inputs) =>
        Settings.InputSharing.Enabled && inputs.Any(item =>
            (item.Key == Settings.QuickToggleMonitorId && item.Value == Settings.QuickToggleInputB) ||
            Settings.OwnerOf(item.Key, item.Value) is { IsThis: false });

    private async Task<bool> SwitchWithKeyboardAsync(string monitorId, byte input)
    {
        var remote = input == Settings.QuickToggleInputB;
        var wasRemote = monitors.Monitors.FirstOrDefault(item => item.Id == monitorId)?.CurrentInput
                        == Settings.QuickToggleInputB;

        // Deskflow installs its hook asynchronously and consumes remote keys.
        // Put our observer ahead of it before handing the keyboard away.
        shortcut.EnsureFirstInHookChain();
        if (remote && !shortcut.IsRegistered)
        {
            throw new InvalidOperationException(
                "The shortcut that brings you back is not working, so the monitor was not changed.");
        }

        await shortcut.WaitForShortcutReleaseAsync();
        try
        {
            if (remote)
            {
                await link.SetInputTargetAsync(true);
            }
            else
            {
                await BringKeyboardHomeAsync();
            }

            // Deskflow can reinstall its hooks as it starts sending.
            shortcut.EnsureFirstInHookChain();
            var confirmed = await monitors.SwitchAsync(monitorId, input);
            _mayRecover = true;
            return confirmed;
        }
        catch
        {
            await RestoreKeyboardAsync(wasRemote);
            throw;
        }
    }

    private async Task BringKeyboardHomeAsync()
    {
        try
        {
            if (link.IsRunning)
            {
                await link.SetInputTargetAsync(false);
            }
        }
        catch (Exception)
        {
            // The way home must not depend on Deskflow agreeing. Without its
            // server the keyboard belongs to this computer again.
            link.Stop();
        }
    }

    private async Task RestoreKeyboardAsync(bool remote)
    {
        try
        {
            if (link.IsRunning)
            {
                await link.SetInputTargetAsync(remote, force: true);
            }
        }
        catch (Exception)
        {
            // Stopping our server frees the keyboard on this computer even when
            // its control channel no longer responds.
            link.Stop();
        }
    }
}
