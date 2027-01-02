// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Moniswitch.Core;

public sealed class AppSettings
{
    public const int CurrentVersion = 7;

    public int Version { get; set; } = CurrentVersion;
    public bool PrivacyView { get; set; } = true;
    public string? QuickToggleMonitorId { get; set; }
    public byte? QuickToggleInputA { get; set; }
    public byte? QuickToggleInputB { get; set; }
    public HotkeySettings Hotkey { get; set; } = new();
    public List<SwitchProfile> Profiles { get; set; } = [];
    public InputSharingSettings InputSharing { get; set; } = new();
    public LanCanvasSettings LanCanvas { get; set; } = new();
    public List<Computer> Computers { get; set; } = [];
    public List<InputOwner> InputOwners { get; set; } = [];

    [JsonIgnore] public Computer ThisComputer => Computers.First(item => item.IsThis);
    [JsonIgnore] public Computer OtherComputer => Computers.First(item => !item.IsThis);

    public Computer? OwnerOf(string monitorId, byte input) =>
        InputOwners.FirstOrDefault(item => item.MonitorId == monitorId && item.Input == input) is { } owner
            ? Computers.FirstOrDefault(item => item.Id == owner.ComputerId)
            : null;

    /// <summary>
    /// Records which computer a cable belongs to. The main monitor's two inputs
    /// also decide where the keyboard goes, so they follow the person's choice.
    /// </summary>
    public void SetOwner(string monitorId, byte input, string? computerId)
    {
        InputOwners.RemoveAll(item => item.MonitorId == monitorId &&
            (item.Input == input || item.ComputerId == computerId));
        if (computerId is null)
        {
            return;
        }

        if (monitorId != QuickToggleMonitorId)
        {
            InputOwners.Add(new InputOwner(monitorId, input, computerId));
            return;
        }

        var (oldA, oldB) = (QuickToggleInputA, QuickToggleInputB);
        if (computerId == ThisComputer.Id)
        {
            QuickToggleInputA = input;
            QuickToggleInputB = oldB == input ? oldA : oldB;
        }
        else
        {
            QuickToggleInputB = input;
            QuickToggleInputA = oldA == input ? oldB : oldA;
        }

        InputOwners.RemoveAll(item => item.MonitorId == monitorId);
        if (QuickToggleInputA is { } here)
        {
            InputOwners.Add(new InputOwner(monitorId, here, ThisComputer.Id));
        }

        if (QuickToggleInputB is { } there)
        {
            InputOwners.Add(new InputOwner(monitorId, there, OtherComputer.Id));
        }
    }

    /// <summary>
    /// Windows can give a monitor a new number inside its id, after a driver
    /// update for example. The model and the connector stay the same, so what was
    /// saved for the old id is moved to the new one when only one monitor fits.
    /// </summary>
    /// <returns>True when something moved and the settings need saving.</returns>
    public bool FollowMonitors(IReadOnlyCollection<string> connected)
    {
        var saved = InputOwners.Select(item => item.MonitorId)
            .Concat(Profiles.SelectMany(item => item.Assignments.Keys))
            .Concat(QuickToggleMonitorId is { } main ? [main] : [])
            .Distinct().Where(id => !connected.Contains(id)).ToArray();
        var moved = false;
        foreach (var old in saved)
        {
            if (DisplayIdentity.StableKey(old) is not { } key ||
                connected.Where(id => DisplayIdentity.StableKey(id) == key).ToArray() is not [var current])
            {
                continue;
            }

            moved = true;
            var owners = InputOwners.Where(item => item.MonitorId == old).ToArray();
            InputOwners.RemoveAll(item => item.MonitorId == old);
            if (QuickToggleMonitorId == old)
            {
                // Its cables must keep agreeing with the shortcut pair.
                QuickToggleMonitorId = current;
                InputOwners.RemoveAll(item => item.MonitorId == current);
            }

            // Otherwise what was saved for the new id is newer, so it wins.
            var known = InputOwners.Any(item => item.MonitorId == current);
            InputOwners.AddRange(known ? [] : owners.Select(item => item with { MonitorId = current }));
            foreach (var profile in Profiles)
            {
                if (profile.Assignments.Remove(old, out var input))
                {
                    profile.Assignments.TryAdd(current, input);
                }
            }
        }

        return moved;
    }

    internal void Repair()
    {
        Hotkey ??= new HotkeySettings();
        Profiles ??= [];
        InputSharing ??= new InputSharingSettings();
        LanCanvas ??= new LanCanvasSettings();
        Computers ??= [];
        InputOwners ??= [];
        if (!Computers.Any(item => item.IsThis))
        {
            Computers.Insert(0, new Computer("this", OperatingSystem.IsMacOS() ? "This Mac" : "This PC", IsThis: true));
        }

        if (Computers.All(item => item.IsThis))
        {
            var name = InputSharing.Enabled ? DefaultName(InputSharing.RemotePlatform) : "Other computer";
            Computers.Add(new Computer("other", name, IsThis: false));
        }
    }

    internal static string DefaultName(RemotePlatform platform) => platform switch
    {
        RemotePlatform.MacOS => "Mac",
        RemotePlatform.Windows => "Windows PC",
        _ => "Linux PC"
    };

    /// <summary>
    /// 0.2.0 kept inputs without saying whose they are, except in two places:
    /// the shortcut pair while input sharing was on, and the two linked routes.
    /// </summary>
    internal void ImportOwners()
    {
        if (!InputSharing.Enabled)
        {
            return;
        }

        var here = Profiles.FirstOrDefault(item => item.Id == InputSharing.WindowsProfileId)?.Assignments ?? [];
        var there = Profiles.FirstOrDefault(item => item.Id == InputSharing.LinuxProfileId)?.Assignments ?? [];
        foreach (var (monitorId, input) in here)
        {
            InputOwners.Add(new InputOwner(monitorId, input, ThisComputer.Id));
        }

        // A route for the other computer can leave a monitor on this one.
        foreach (var (monitorId, input) in there.Where(item => here.TryGetValue(item.Key, out var own) && own != item.Value))
        {
            InputOwners.Add(new InputOwner(monitorId, input, OtherComputer.Id));
        }

        if (QuickToggleMonitorId is { } main && QuickToggleInputA is { } a && QuickToggleInputB is { } b && a != b)
        {
            InputOwners.RemoveAll(item => item.MonitorId == main);
            InputOwners.Add(new InputOwner(main, a, ThisComputer.Id));
            InputOwners.Add(new InputOwner(main, b, OtherComputer.Id));
        }
    }
}

public sealed record Computer(string Id, string Name, bool IsThis)
{
    /// <summary>The default name is a description, so it only has a capital at the start of a sentence.</summary>
    [JsonIgnore] public string InSentence => Name is "This PC" or "This Mac" ? $"this{Name["This".Length..]}" : Name;
}

public sealed record InputOwner(string MonitorId, byte Input, string ComputerId);

public sealed class LanCanvasSettings
{
    public bool Enabled { get; set; }
    public string DisplayTarget { get; set; } = "all";
    public string LinuxHost { get; set; } = string.Empty;
    public string LinuxUser { get; set; } = string.Empty;
    public string? SshKeyPath { get; set; }
    public string? MoonlightExecutablePath { get; set; }
    public int FramesPerSecond { get; set; } = 60;
    public int BitrateKbps { get; set; } = 60000;
}

public sealed class InputSharingSettings
{
    public bool Enabled { get; set; }
    public bool StartWithWindows { get; set; }
    public string WindowsScreenName { get; set; } = "windows-pc";

    // Kept under its original JSON name so existing settings still load. It
    // names whichever computer receives input: Linux or macOS.
    public string LinuxScreenName { get; set; } = "linux-pc";
    public RemotePlatform RemotePlatform { get; set; } = RemotePlatform.Linux;
    public bool MacPcShortcuts { get; set; } = true;
    public string? WindowsProfileId { get; set; }
    public string? LinuxProfileId { get; set; }
    public string? DeskflowExecutablePath { get; set; }

    /// <summary>The certificate of the one computer that may receive the keyboard, where Moniswitch sends it itself.</summary>
    public string? ReceiverPin { get; set; }
}

public enum RemotePlatform
{
    Linux,
    MacOS,
    Windows
}

public static class RemotePlatformText
{
    public static string Name(RemotePlatform platform) =>
        platform switch
        {
            RemotePlatform.MacOS => "Mac",
            RemotePlatform.Windows => "Windows",
            _ => "Linux"
        };

    public static string DefaultScreenName(RemotePlatform platform) =>
        platform switch
        {
            RemotePlatform.MacOS => "mac-pc",
            RemotePlatform.Windows => "other-windows-pc",
            _ => "linux-pc"
        };
}

public sealed class SwitchProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled profile";
    public Dictionary<string, byte> Assignments { get; set; } = [];
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();

    public SettingsStore(string? directoryPath = null)
    {
        DirectoryPath = string.IsNullOrWhiteSpace(directoryPath)
            ? DefaultDirectory
            : Path.GetFullPath(directoryPath);
        FilePath = Path.Combine(DirectoryPath, "settings.json");
        Current = Load();
        Current.Repair();
    }

    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moniswitch");

    public string DirectoryPath { get; }
    public string FilePath { get; }
    public AppSettings Current { get; }

    /// <summary>Something the person should know about how the settings were loaded.</summary>
    public string? Notice { get; private set; }

    /// <summary>False when the file must not be replaced, so that nothing in it is lost.</summary>
    public bool CanSave { get; private set; } = true;

    public void Save()
    {
        lock (_gate)
        {
            if (!CanSave)
            {
                return;
            }

            Directory.CreateDirectory(DirectoryPath);
            var temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Current, JsonOptions));
            File.Move(temporaryPath, FilePath, overwrite: true);
        }
    }

    /// <summary>Copies the settings file as it is now, before a change nobody asked for.</summary>
    public bool KeepCopy(string name) => !File.Exists(FilePath) || Keep(name);

    private AppSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions)
                ?? new AppSettings();
            // 0.2.0 does not know these lists and drops them when it saves.
            var lostOwners = settings.Computers is not { Count: > 0 } && settings.InputOwners is not { Count: > 0 };
            settings.Repair();
            if (settings.Version > AppSettings.CurrentVersion)
            {
                CanSave = false;
                Notice = "These settings come from a newer Moniswitch. Changes you make here are not saved.";
            }
            else if (settings.Version < AppSettings.CurrentVersion)
            {
                Keep($"settings.v{settings.Version}.json");
                settings.ImportOwners();
                settings.Version = AppSettings.CurrentVersion;
            }
            else if (lostOwners)
            {
                settings.ImportOwners();
            }

            return settings;
        }
        catch (JsonException)
        {
            // A malformed file must not stop the app from opening. The first
            // save comes soon after launch, so keep the original before that.
            if (Keep("settings.damaged.json"))
            {
                Notice = "The settings file was damaged, so Moniswitch started fresh. " +
                         "The old file is kept as settings.damaged.json.";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CanSave = false;
            Notice = "The settings file could not be opened. Changes you make here are not saved.";
        }

        return new AppSettings();
    }

    private bool Keep(string name)
    {
        try
        {
            File.Copy(FilePath, Path.Combine(DirectoryPath, name), overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CanSave = false;
            Notice = "Moniswitch could not make a copy of the old settings. Changes you make here are not saved.";
            return false;
        }
    }
}
