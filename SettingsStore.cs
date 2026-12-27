using System.Text.Json;
using System.Text.Json.Serialization;

namespace Moniswitch;

internal sealed class AppSettings
{
    public int Version { get; set; } = 6;
    public bool PrivacyView { get; set; } = true;
    public string? QuickToggleMonitorId { get; set; }
    public byte? QuickToggleInputA { get; set; }
    public byte? QuickToggleInputB { get; set; }
    public HotkeySettings Hotkey { get; set; } = new();
    public List<SwitchProfile> Profiles { get; set; } = [];
    public InputSharingSettings InputSharing { get; set; } = new();
    public LanCanvasSettings LanCanvas { get; set; } = new();
}

internal sealed class LanCanvasSettings
{
    public bool Enabled { get; set; }
    public string DisplayTarget { get; set; } = LanCanvasController.AllDisplaysTarget;
    public string LinuxHost { get; set; } = string.Empty;
    public string LinuxUser { get; set; } = string.Empty;
    public string? SshKeyPath { get; set; }
    public string? MoonlightExecutablePath { get; set; }
    public int FramesPerSecond { get; set; } = 60;
    public int BitrateKbps { get; set; } = 60000;
}

internal sealed class InputSharingSettings
{
    public bool Enabled { get; set; }
    public bool StartWithWindows { get; set; } = false;
    public string WindowsScreenName { get; set; } = "windows-pc";
    // Kept under its original JSON name so existing settings still load. It
    // names whichever computer receives input: Linux or macOS.
    public string LinuxScreenName { get; set; } = "linux-pc";
    public RemotePlatform RemotePlatform { get; set; } = RemotePlatform.Linux;
    public bool MacPcShortcuts { get; set; } = true;
    public string? WindowsProfileId { get; set; }
    public string? LinuxProfileId { get; set; }
    public string? DeskflowExecutablePath { get; set; }
}

internal enum RemotePlatform
{
    Linux,
    MacOS
}

internal static class RemotePlatformText
{
    public static string Name(RemotePlatform platform) =>
        platform == RemotePlatform.MacOS ? "Mac" : "Linux";

    public static string DefaultScreenName(RemotePlatform platform) =>
        platform == RemotePlatform.MacOS ? "mac-pc" : "linux-pc";
}

internal sealed class SwitchProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled profile";
    public Dictionary<string, byte> Assignments { get; set; } = [];
}

internal sealed class SettingsStore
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
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        DirectoryPath = string.IsNullOrWhiteSpace(directoryPath)
            ? Path.Combine(localAppData, "Moniswitch")
            : Path.GetFullPath(directoryPath);
        FilePath = Path.Combine(DirectoryPath, "settings.json");
        Current = Load();
    }

    public string DirectoryPath { get; }
    public string FilePath { get; }
    public AppSettings Current { get; }

    /// <summary>Set when settings.json could not be read and was kept aside.</summary>
    public string? DamagedCopyPath { get; private set; }

    public void Save()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(DirectoryPath);
            var temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Current, JsonOptions));
            File.Move(temporaryPath, FilePath, overwrite: true);
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions)
                    ?? new AppSettings();
                settings.Hotkey ??= new HotkeySettings();
                settings.Profiles ??= [];
                settings.InputSharing ??= new InputSharingSettings();
                settings.LanCanvas ??= new LanCanvasSettings();
                settings.Version = Math.Max(settings.Version, 6);
                return settings;
            }
        }
        catch
        {
            // A malformed user-edited file should never prevent the app from
            // opening. The display scan saves soon after launch, so keep the
            // original before it is replaced.
            KeepDamagedCopy();
        }

        return new AppSettings();
    }

    private void KeepDamagedCopy()
    {
        try
        {
            var copyPath = Path.Combine(DirectoryPath, "settings.damaged.json");
            File.Copy(FilePath, copyPath, overwrite: true);
            DamagedCopyPath = copyPath;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The file cannot be read at all, so there is nothing to keep.
        }
    }
}
