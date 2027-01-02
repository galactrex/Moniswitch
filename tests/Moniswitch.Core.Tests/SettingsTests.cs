// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class SettingsTests
{
    private const string Old = """
        {
          "Version": 6, "PrivacyView": false,
          "QuickToggleMonitorId": "main", "QuickToggleInputA": 15, "QuickToggleInputB": 17,
          "Hotkey": { "KeyCode": 77, "Control": true, "Alt": true, "Shift": false },
          "Profiles": [
            { "Id": "w", "Name": "Windows", "Assignments": { "main": 15, "left": 15, "right": 15 } },
            { "Id": "l", "Name": "Linux", "Assignments": { "main": 17, "left": 17, "right": 15 } }
          ],
          "InputSharing": { "Enabled": SHARING, "RemotePlatform": "Linux", "LinuxScreenName": "box",
                            "WindowsProfileId": "w", "LinuxProfileId": "l" }
        }
        """;

    public static IReadOnlyList<Check> All =>
    [
        new("0.2.0 settings keep every number", () =>
        {
            var settings = Load(Old.Replace("SHARING", "true")).Current;
            Equal<byte?>(15, settings.QuickToggleInputA);
            Equal<byte?>(17, settings.QuickToggleInputB);
            Equal("main", settings.QuickToggleMonitorId);
            Equal("Ctrl + Alt + M", settings.Hotkey.ToBinding().DisplayText);
            Equal("box", settings.InputSharing.LinuxScreenName);
            Equal(2, settings.Profiles.Count);
            Equal(false, settings.PrivacyView);
        }),
        new("linked routes say which cable is whose", () =>
        {
            var settings = Load(Old.Replace("SHARING", "true")).Current;
            Equal(true, settings.OwnerOf("main", 15)?.IsThis);
            Equal(false, settings.OwnerOf("main", 17)?.IsThis);
            Equal(false, settings.OwnerOf("left", 17)?.IsThis);
            Equal(true, settings.OwnerOf("right", 15)?.IsThis);
            Equal(null, settings.OwnerOf("right", 17));
        }),
        new("without input sharing nobody owns an input", () =>
            Equal(0, Load(Old.Replace("SHARING", "false")).Current.InputOwners.Count)),
        new("the old file is kept before the first change", () =>
        {
            var store = Load(Old.Replace("SHARING", "true"));
            store.Save();
            Equal(Old.Replace("SHARING", "true"),
                File.ReadAllText(Path.Combine(store.DirectoryPath, "settings.v6.json")));
            Equal(3 + 2, new SettingsStore(store.DirectoryPath).Current.InputOwners.Count);
        }),
        new("settings from a newer version are not overwritten", () =>
        {
            const string newer = """{ "Version": 99, "Future": "keep me" }""";
            var store = Load(newer);
            store.Save();
            Equal(newer, File.ReadAllText(store.FilePath));
            True(store.Notice is not null, "nobody was told");
        }),
        new("cables 0.2.0 dropped are found again, and cables someone cleared are not", () =>
        {
            var dropped = Old.Replace("SHARING", "true").Replace("\"Version\": 6", "\"Version\": 7");
            var store = Load(dropped);
            Equal(5, store.Current.InputOwners.Count);
            store.Current.InputOwners.Clear();
            store.Save();
            Equal(0, new SettingsStore(store.DirectoryPath).Current.InputOwners.Count);
        }),
        new("a damaged file is kept", () =>
        {
            var store = Load("{ \"Profiles\": [ broken");
            store.Save();
            True(File.ReadAllText(Path.Combine(store.DirectoryPath, "settings.damaged.json")).Contains("broken"), "lost");
            True(store.Notice is not null, "nobody was told");
        }),
        new("a fresh start knows this computer and stores no machine name", () =>
        {
            var store = new SettingsStore(TemporaryFolder());
            store.Save();
            Equal(OperatingSystem.IsMacOS() ? "This Mac" : "This PC", store.Current.ThisComputer.Name);
            True(!File.ReadAllText(store.FilePath).Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase),
                "the machine name was stored");
        }),
        new("swapping the main monitor's cables swaps the shortcut pair", () =>
        {
            var settings = Load(Old.Replace("SHARING", "true")).Current;
            settings.SetOwner("main", 17, settings.ThisComputer.Id);
            Equal<byte?>(17, settings.QuickToggleInputA);
            Equal<byte?>(15, settings.QuickToggleInputB);
            Equal(true, settings.OwnerOf("main", 17)?.IsThis);
            Equal(false, settings.OwnerOf("main", 15)?.IsThis);
        }),
        new("naming another monitor's cable leaves the shortcut alone", () =>
        {
            var settings = Load(Old.Replace("SHARING", "true")).Current;
            settings.SetOwner("right", 17, settings.OtherComputer.Id);
            Equal(false, settings.OwnerOf("right", 17)?.IsThis);
            Equal<byte?>(17, settings.QuickToggleInputB);
            settings.SetOwner("right", 17, null);
            Equal(null, settings.OwnerOf("right", 17));
            Equal(true, settings.OwnerOf("right", 15)?.IsThis);
        }),
        new("a monitor Windows renumbered keeps its cables and routes", () =>
        {
            var settings = Renumbered().Current;
            Equal(true, settings.FollowMonitors(["left", NewId]));
            Equal(NewId, settings.QuickToggleMonitorId);
            Equal(true, settings.OwnerOf(NewId, 15)?.IsThis);
            Equal(false, settings.OwnerOf(NewId, 17)?.IsThis);
            Equal("15,17", string.Join(",", settings.Profiles.Select(item => item.Assignments[NewId])));
            True(settings.Profiles.All(item => !item.Assignments.ContainsKey(OldId)), "the old id is still in a route");
            Equal(false, settings.FollowMonitors(["left", NewId]));
        }),
        new("two monitors that both fit are not guessed between", () =>
        {
            var settings = Renumbered().Current;
            Equal(false, settings.FollowMonitors([NewId, NewId.Replace("&1&", "&2&")]));
            Equal(OldId, settings.QuickToggleMonitorId);
        }),
        new("another model or connector is another monitor", () =>
        {
            var settings = Renumbered().Current;
            Equal(false, settings.FollowMonitors([NewId.Replace("UID4357", "UID43570"), NewId.Replace("ABC1234", "HWP3020")]));
        }),
        new("what was matched after the renumbering wins, except against the shortcut pair", () =>
        {
            var settings = Renumbered().Current;
            settings.InputOwners.Add(new InputOwner(NewId, 18, settings.OtherComputer.Id));
            settings.QuickToggleMonitorId = "left";
            settings.FollowMonitors([NewId, "left"]);
            Equal("18", string.Join(",", settings.InputOwners.Where(item => item.MonitorId == NewId).Select(item => item.Input)));

            settings = Renumbered().Current;
            settings.InputOwners.Add(new InputOwner(NewId, 18, settings.OtherComputer.Id));
            settings.FollowMonitors([NewId]);
            Equal("15,17", string.Join(",", settings.InputOwners.Where(item => item.MonitorId == NewId).Select(item => item.Input)));
        })
    ];

    public const string OldId = @"\\?\DISPLAY#ABC1234#5&2a3b4c5&0&UID4357#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    public const string NewId = @"\\?\DISPLAY#ABC1234#5&2a3b4c5&1&UID4357#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

    /// <summary>Saved while the main monitor still had its old id.</summary>
    public static SettingsStore Renumbered() =>
        Load(Old.Replace("SHARING", "true").Replace("\"main\"", System.Text.Json.JsonSerializer.Serialize(OldId).Replace("\\u0026", "&")));

    public static SettingsStore Load(string json)
    {
        var folder = TemporaryFolder();
        File.WriteAllText(Path.Combine(folder, "settings.json"), json);
        return new SettingsStore(folder);
    }

    public static SettingsStore Linked() => Load(Old.Replace("SHARING", "true"));
    public static SettingsStore Unlinked() => Load(Old.Replace("SHARING", "false"));
}
