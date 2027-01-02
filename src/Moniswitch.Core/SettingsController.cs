// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Core;

public sealed record LinkForm(
    RemotePlatform Platform, string ThisName, string OtherName, string DeskflowPath, bool CtrlIsCommand);

public sealed record CanvasForm(
    string Target, string Host, string User, string KeyPath, string MoonlightPath, int FramesPerSecond, int Megabits);

/// <summary>Everything Settings can change. Methods that can refuse return the reason, or null when it worked.</summary>
public sealed class SettingsController(
    DeskController desk, SettingsStore store, SwitchCoordinator coordinator, IInputLink link, IShortcutGuard shortcut,
    ISystemSettings system, IDoorkeeper? door = null)
{
    private const int LongestName = 40;

    public DeskController Desk => desk;
    public ISystemSettings System => system;
    private AppSettings Settings => store.Current;

    /// <summary>The computer that waits to be let in, or null.</summary>
    public Applicant? Applicant => Settings.InputSharing.Enabled ? door?.Applicant : null;

    public string? SetShortcut(Keys pressed)
    {
        if (!HotkeyFormatter.TryCreate(pressed, out var binding, out var problem))
        {
            return problem;
        }

        if (binding is { Control: false, Alt: false, Key: < Keys.F1 or > Keys.F24 })
        {
            // Shift and a letter is how capitals are typed.
            return "Add Ctrl or Alt, so that typing cannot switch your screens.";
        }

        Settings.Hotkey.Set(binding);
        shortcut.SetBinding(binding);
        desk.Commit();
        return null;
    }

    public void SetPrivateView(bool isPrivate)
    {
        Settings.PrivacyView = isPrivate;
        desk.HideNoticeDetails();
        desk.Commit();
    }

    public void SetStartup(bool enabled)
    {
        Settings.InputSharing.StartWithWindows = enabled;
        system.SetStartup(enabled);
        desk.Commit();
    }

    /// <summary>Writes the start-up entry again, because the app may have moved or the entry may be gone.</summary>
    public void RestoreStartup()
    {
        if (!Settings.InputSharing.StartWithWindows)
        {
            return;
        }

        try
        {
            system.SetStartup(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            desk.Report($"Moniswitch cannot open when you log in. {exception.Message}");
        }
    }

    public string? RenameComputer(string id, string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > LongestName)
        {
            return $"Use a name of 1 to {LongestName} characters.";
        }

        if (Settings.Computers.Any(item => item.Id != id && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return "Both computers cannot have the same name.";
        }

        Rename(id, name);
        desk.Commit();
        return null;
    }

    /// <summary>The two cables to offer for a screen: the matched ones, or else the best guess.</summary>
    public (byte Here, byte There)? SuggestCables(string monitorId) => desk.SuggestCables(monitorId);

    /// <summary>Chooses the screen the shortcut swaps, and which cable is whose. Switches nothing.</summary>
    /// <param name="windowMonitorId">The monitor Settings is on, which shows this computer.</param>
    public string? SetMainScreen(string monitorId, byte here, byte there, string? windowMonitorId)
    {
        if (desk.IsSwitching)
        {
            return DeskController.WaitForSwitch;
        }

        if (here == there)
        {
            return "The two computers need different cables.";
        }

        if (monitorId == windowMonitorId &&
            desk.Screens.FirstOrDefault(item => item.Id == monitorId)?.Current is { } shown && shown.Input != here)
        {
            var self = Settings.ThisComputer.InSentence;
            return $"You are looking at {self} on {shown.InputName}, so that is the cable of {self} on this screen.";
        }

        coordinator.TrustRoute(false);
        Settings.QuickToggleMonitorId = monitorId;
        Settings.QuickToggleInputA = here;
        Settings.QuickToggleInputB = there;
        Settings.SetOwner(monitorId, here, Settings.ThisComputer.Id);
        desk.Commit();
        return null;
    }

    public async Task<string?> SaveLinkAsync(LinkForm form)
    {
        // Moniswitch knows a receiver by its certificate. Only Deskflow goes by names.
        var usesDeskflow = desk.Features.UsesDeskflow;
        if (usesDeskflow && ProblemWith(form) is { } refused)
        {
            return refused;
        }

        var other = Settings.OtherComputer;
        if (other.Name == "Other computer" || other.Name == AppSettings.DefaultName(Settings.InputSharing.RemotePlatform))
        {
            Rename(other.Id, AppSettings.DefaultName(form.Platform));
        }

        var sharing = Settings.InputSharing;
        sharing.RemotePlatform = form.Platform;
        if (usesDeskflow)
        {
            sharing.WindowsScreenName = form.ThisName.Trim();
            sharing.LinuxScreenName = form.OtherName.Trim();
            sharing.DeskflowExecutablePath = form.DeskflowPath.Trim() is { Length: > 0 } path ? path : null;
        }

        sharing.MacPcShortcuts = form.CtrlIsCommand;
        sharing.Enabled = true;
        if (Settings is { QuickToggleMonitorId: { } main, QuickToggleInputA: { } here, QuickToggleInputB: not null })
        {
            // The keyboard follows this pair, so the window has to name it too.
            Settings.SetOwner(main, here, Settings.ThisComputer.Id);
        }

        desk.Commit();
        await coordinator.RestartLinkAsync();
        desk.Commit();
        return link.Problem is { } problem ? $"{problem}." : null;
    }

    /// <summary>Sends the keyboard to this computer and no other from now on.</summary>
    public void Allow(Applicant applicant)
    {
        door?.Allow(applicant);
        desk.Commit();
    }

    public async Task TurnOffLinkAsync()
    {
        Settings.InputSharing.Enabled = false;
        desk.Commit();
        await coordinator.RestartLinkAsync();
        desk.Commit();
    }

    /// <summary>A new route starts as the desk is now.</summary>
    public SwitchProfile AddRoute()
    {
        var number = 1;
        string Name() => number == 1 ? "New route" : $"New route {number}";
        while (Settings.Profiles.Any(item => item.Name == Name()))
        {
            number++;
        }

        var route = new SwitchProfile
        {
            Name = Name(),
            Assignments = desk.Screens.Where(item => item is { Answers: true, Current: not null })
                .ToDictionary(item => item.Id, item => item.Current!.Input)
        };
        Settings.Profiles.Add(route);
        desk.Commit();
        return route;
    }

    public string? RenameRoute(SwitchProfile route, string name)
    {
        if (name.Trim().Length is 0 or > LongestName)
        {
            return $"Use a name of 1 to {LongestName} characters.";
        }

        route.Name = name.Trim();
        desk.Commit();
        return null;
    }

    /// <param name="input">Null leaves that monitor as it is.</param>
    public void SetRouteInput(SwitchProfile route, string monitorId, byte? input)
    {
        if (input is { } value)
        {
            route.Assignments[monitorId] = value;
        }
        else
        {
            route.Assignments.Remove(monitorId);
        }

        desk.Commit();
    }

    public void DeleteRoute(SwitchProfile route)
    {
        Settings.Profiles.RemoveAll(item => item.Id == route.Id);
        desk.Commit();
    }

    public void SaveCanvas(CanvasForm form)
    {
        static string? Optional(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var canvas = Settings.LanCanvas;
        canvas.DisplayTarget = form.Target;
        canvas.LinuxHost = form.Host.Trim();
        canvas.LinuxUser = form.User.Trim();
        canvas.SshKeyPath = Optional(form.KeyPath);
        canvas.MoonlightExecutablePath = Optional(form.MoonlightPath);
        canvas.FramesPerSecond = Math.Clamp(form.FramesPerSecond, 30, 120);
        canvas.BitrateKbps = Math.Clamp(form.Megabits, 10, 150) * 1000;
        canvas.Enabled = canvas.LinuxHost.Length > 0 && canvas.LinuxUser.Length > 0;
        desk.Commit();
    }

    private string? ProblemWith(LinkForm form)
    {
        if (string.IsNullOrWhiteSpace(form.ThisName) || string.IsNullOrWhiteSpace(form.OtherName))
        {
            return "Fill in both link names.";
        }

        if (ScreenNames.Conflict(form.ThisName, form.OtherName, form.Platform))
        {
            return "The two link names must be different.";
        }

        var path = form.DeskflowPath.Trim();
        if (path.Length == 0 ? system.FindDeskflow() is null : !File.Exists(path))
        {
            return "Deskflow was not found. Install it, or choose where deskflow-core.exe is.";
        }

        return null;
    }

    private void Rename(string id, string name)
    {
        var index = Settings.Computers.FindIndex(item => item.Id == id);
        Settings.Computers[index] = Settings.Computers[index] with { Name = name };
    }
}
