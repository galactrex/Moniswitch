// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class SettingsControllerTests
{
    private static readonly LinkForm Link = new(RemotePlatform.Linux, "windows-pc", "linux-pc", "", true);

    public static IReadOnlyList<Check> All =>
    [
        new("a new shortcut is saved, listened for and shown", () =>
        {
            var desk = new Desk();
            var shown = 0;
            desk.Controller.Changed += () => shown++;
            Equal(null, desk.Settings.SetShortcut(Keys.Control | Keys.Shift | Keys.F1));
            Equal("Ctrl + Shift + F1", desk.Shortcut.Binding?.DisplayText);
            Equal("Ctrl + Shift + F1", Saved(desk).Hotkey.ToBinding().DisplayText);
            Equal(1, shown);
        }),
        new("the start-up entry is written again when the setting is on, and a failure is told", async () =>
        {
            var desk = new Desk();
            desk.Settings.RestoreStartup();
            Equal(null, desk.System.Startup);
            desk.Store.Current.InputSharing.StartWithWindows = true;
            desk.Settings.RestoreStartup();
            Equal(true, desk.System.Startup);
            desk.System.StartupError = "no access";
            desk.Settings.RestoreStartup();
            await desk.Controller.RefreshAsync();
            True(desk.Controller.Notice?.Text.Contains("no access") == true, "nobody was told");
        }),
        new("a shortcut that typing could trigger is refused", () =>
        {
            var desk = new Desk();
            foreach (var keys in new[] { Keys.M, Keys.Shift | Keys.M, Keys.Control | (Keys)0x90, Keys.Control | Keys.ControlKey })
            {
                True(desk.Settings.SetShortcut(keys) is not null, $"{keys} was accepted");
            }

            Equal(null, desk.Shortcut.Binding);
            Equal("Ctrl + Alt + M", desk.Store.Current.Hotkey.ToBinding().DisplayText);
            Equal(null, desk.Settings.SetShortcut(Keys.Shift | Keys.F1));
        }),
        new("pressing the shortcut while choosing a new one switches nothing", async () =>
        {
            var desk = new Desk();
            desk.Controller.IsRecordingShortcut = true;
            await desk.Controller.PressShortcutAsync();
            Equal("", desk.Log);
            desk.Controller.IsRecordingShortcut = false;
            await desk.Controller.PressShortcutAsync();
            True(desk.Log.Contains("main:17"), desk.Log);
        }),
        new("the main screen is offered with its matched cables", () =>
        {
            var desk = new Desk();
            Equal(((byte)15, (byte)17), desk.Settings.SuggestCables("main"));
            // Nothing on this one is matched to the other computer.
            Equal(((byte)15, (byte)17), desk.Settings.SuggestCables("right"));
            desk.Store.Current.InputOwners.Clear();
            desk.Monitors.Items[2] = desk.Monitors.Items[2] with { CurrentInput = 17 };
            Equal(((byte)17, (byte)15), desk.Settings.SuggestCables("right"));
            // Only the other computer's cable is known, and it is the one showing.
            desk.Store.Current.SetOwner("right", 17, desk.Store.Current.OtherComputer.Id);
            Equal(((byte)15, (byte)17), desk.Settings.SuggestCables("right"));
            Equal(null, desk.Settings.SuggestCables("gone"));
        }),
        new("choosing the main screen saves both cables and switches nothing", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            Equal(null, desk.Settings.SetMainScreen("right", 15, 17, "left"));
            var saved = Saved(desk);
            Equal("right 15 17", $"{saved.QuickToggleMonitorId} {saved.QuickToggleInputA} {saved.QuickToggleInputB}");
            Equal(true, saved.OwnerOf("right", 15)?.IsThis);
            Equal(false, saved.OwnerOf("right", 17)?.IsThis);
            Equal("", desk.Log);

            // The keyboard must not jump after the screen that is main now.
            desk.Monitors.Items[2] = desk.Monitors.Items[2] with { CurrentInput = 17 };
            await desk.Controller.TickAsync();
            Equal("", desk.Log);
        }),
        new("two cables of one screen cannot be the same or the wrong way round", () =>
        {
            var desk = new Desk();
            True(desk.Settings.SetMainScreen("main", 15, 15, null) is not null, "the same cable twice");
            True(desk.Settings.SetMainScreen("main", 17, 15, "main") is not null, "this PC is visible on 15");
            Equal<byte?>(15, desk.Store.Current.QuickToggleInputA);
            Equal(null, desk.Settings.SetMainScreen("main", 17, 15, "left"));
        }),
        new("the link starts again with what was typed", async () =>
        {
            var desk = new Desk(store: SettingsTests.Unlinked());
            Equal(null, await desk.Settings.SaveLinkAsync(Link with { Platform = RemotePlatform.MacOS, OtherName = " mac ", CtrlIsCommand = false }));
            Equal("stop start", desk.Log);
            var saved = Saved(desk);
            Equal("True MacOS mac False", $"{saved.InputSharing.Enabled} {saved.InputSharing.RemotePlatform} {saved.InputSharing.LinuxScreenName} {saved.InputSharing.MacPcShortcuts}");
            Equal("Mac", saved.OtherComputer.Name);
            Equal(false, saved.OwnerOf("main", 17)?.IsThis);
            Equal(true, saved.OwnerOf("main", 15)?.IsThis);
        }),
        new("a name someone chose survives changing the system", async () =>
        {
            var desk = new Desk();
            Equal(null, desk.Settings.RenameComputer("other", "Studio"));
            await desk.Settings.SaveLinkAsync(Link with { Platform = RemotePlatform.MacOS });
            Equal("Studio", desk.Store.Current.OtherComputer.Name);
        }),
        new("a link that cannot work is refused before anything stops", async () =>
        {
            var desk = new Desk();
            True(await desk.Settings.SaveLinkAsync(Link with { OtherName = " " }) is not null, "no name");
            True(await desk.Settings.SaveLinkAsync(Link with { OtherName = "WINDOWS-PC" }) is not null, "the same name twice");
            True(await desk.Settings.SaveLinkAsync(Link with { DeskflowPath = "Z:\\nowhere.exe" }) is not null, "a missing file");
            desk.System.Deskflow = null;
            True(await desk.Settings.SaveLinkAsync(Link) is not null, "no Deskflow");
            Equal("", desk.Log);
            Equal("box", desk.Store.Current.InputSharing.LinuxScreenName);
        }),
        new("without Deskflow nobody has to fill in names or a program", async () =>
        {
            var desk = new Desk(store: SettingsTests.Unlinked(), features: new DeskFeatures(UsesDeskflow: false));
            desk.System.Deskflow = null;
            True(!desk.Controller.KnowsKeyboard, "a receiver cannot know who has the keyboard");
            Equal(null, await desk.Settings.SaveLinkAsync(new LinkForm(RemotePlatform.Windows, "", "", "", true)));
            Equal("True Windows Windows PC", $"{Saved(desk).InputSharing.Enabled} {Saved(desk).InputSharing.RemotePlatform} {Saved(desk).OtherComputer.Name}");
            Equal("box", Saved(desk).InputSharing.LinuxScreenName);
            True(desk.Controller.KnowsKeyboard, "the sender knows");
        }),
        new("the keyboard does not go back by itself after someone took it home", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            await desk.Controller.SwitchAsync("main", 17);
            desk.Link.Reconnect();
            desk.Link.MayRecover = false;
            await desk.Controller.TickAsync();
            True(!desk.Link.IsRemoteActive, "it left again");
            desk.Link.MayRecover = true;
            await desk.Controller.TickAsync();
            True(desk.Link.IsRemoteActive, "a short drop is no longer repaired");
        }),
        new("what stops the link is said", async () =>
        {
            var desk = new Desk();
            desk.Link.Problem = "The port is taken";
            Equal("The port is taken.", await desk.Settings.SaveLinkAsync(Link));
        }),
        new("turning the link off brings the keyboard home and leaves it there", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            await desk.Controller.SwitchAsync("main", 17);
            var before = desk.Log;
            await desk.Settings.TurnOffLinkAsync();
            Equal(before + " stop", desk.Log);
            Equal(false, Saved(desk).InputSharing.Enabled);
            Equal(false, desk.Link.IsRemoteActive);
        }),
        new("restarting the link does not send the keyboard away again", async () =>
        {
            var desk = new Desk();
            await desk.Controller.RefreshAsync();
            await desk.Controller.SwitchAsync("main", 17);
            await desk.Settings.SaveLinkAsync(Link);
            var after = desk.Log;
            await desk.Controller.TickAsync();
            Equal(after, desk.Log);
        }),
        new("computer names are checked", () =>
        {
            var desk = new Desk();
            True(desk.Settings.RenameComputer("this", "  ") is not null, "empty");
            True(desk.Settings.RenameComputer("this", new string('a', 41)) is not null, "too long");
            True(desk.Settings.RenameComputer("this", "linux pc") is not null, "taken");
            Equal(null, desk.Settings.RenameComputer("this", " Studio "));
            Equal("Studio", Saved(desk).ThisComputer.Name);
        }),
        new("a route is saved, changed, renamed and deleted", () =>
        {
            var desk = new Desk(shown: 17);
            desk.Monitors.Items[2] = desk.Monitors.Items[2] with { DdcAvailable = false };
            var route = desk.Settings.AddRoute();
            Equal("New route", route.Name);
            Equal("New route 2", desk.Settings.AddRoute().Name);
            Equal("left=17 main=17", Text(Saved(desk).Profiles.First(item => item.Id == route.Id)));
            desk.Settings.SetRouteInput(route, "left", 15);
            desk.Settings.SetRouteInput(route, "main", null);
            True(desk.Settings.RenameRoute(route, " ") is not null, "an empty name");
            Equal(null, desk.Settings.RenameRoute(route, "Evening"));
            Equal("left=15", Text(Saved(desk).Profiles.First(item => item.Name == "Evening")));
            desk.Settings.DeleteRoute(route);
            Equal("Windows,Linux,New route 2", string.Join(",", Saved(desk).Profiles.Select(item => item.Name)));
            Equal("", desk.Log);
        }),
        new("start-up and private view are kept", () =>
        {
            var desk = new Desk();
            desk.Settings.SetStartup(true);
            desk.Settings.SetPrivateView(true);
            Equal(true, desk.System.Startup);
            Equal("True True", $"{Saved(desk).InputSharing.StartWithWindows} {Saved(desk).PrivacyView}");
        }),
        new("canvas numbers stay within what the stream can do", () =>
        {
            var desk = new Desk();
            desk.Settings.SaveCanvas(new CanvasForm("all", " box.local ", "me", " ", "", 500, 1));
            var canvas = Saved(desk).LanCanvas;
            Equal("True box.local me 120 10000", $"{canvas.Enabled} {canvas.LinuxHost} {canvas.LinuxUser} {canvas.FramesPerSecond} {canvas.BitrateKbps}");
            Equal(null, canvas.SshKeyPath);
        })
    ];

    /// <summary>What a restart would find.</summary>
    private static AppSettings Saved(Desk desk) => new SettingsStore(desk.Store.DirectoryPath).Current;

    private static string Text(SwitchProfile route) =>
        string.Join(" ", route.Assignments.OrderBy(item => item.Key).Select(item => $"{item.Key}={item.Value}"));
}
