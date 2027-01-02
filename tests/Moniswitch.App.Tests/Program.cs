// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moniswitch.App;
using Moniswitch.Core;
using Moniswitch.App.Tests;
using Moniswitch.Core.Tests;
using static Moniswitch.Core.Tests.Checks;

// Any picture will do. Without one the screens are a plain colour.
var wallpaper = Environment.GetEnvironmentVariable("MONISWITCH_TEST_PICTURE");

if (args is ["--window", ..])
{
    // The same app on this desktop, with pretend monitors behind it.
    var pretend = new FakeDesk { StartupProblem = "Moniswitch 0.2.0 keeps this setting until this version replaces it." };
    App.Controller = pretend.Controller;
    App.Settings = pretend.Settings;
    App.Canvas = pretend;
    App.Pictures = new Pictures(() => wallpaper);
    App.StartsHidden = args.Length > 1;
    var show = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    show.Tick += (_, _) =>
    {
        show.Stop();
        var app = (App)Application.Current!;
        if (args is [_, "settings"])
        {
            app.ShowSettings();
        }
        else if (args is [_, "panel", ..])
        {
            app.Panel!.Toggle();
        }

        if (args is [_, "panel", "twice"])
        {
            Avalonia.Threading.DispatcherTimer.RunOnce(app.Panel!.Toggle, TimeSpan.FromSeconds(3));
        }
    };
    return AppBuilder.Configure<App>().UsePlatformDetect().AfterSetup(_ => show.Start()).StartWithClassicDesktopLifetime([]);
}

using var session = HeadlessUnitTestSession.StartNew(typeof(TestApp));

// Comes back on a pool thread. Closing the session from its own thread waits for itself forever.
Task Ui(Func<Task> run) => Task.Run(() =>
    session.Dispatch(async () => { await run(); return true; }, CancellationToken.None).GetAwaiter().GetResult());

async Task<(FakeDesk Desk, MainWindow Window)> Open(
    FakeDesk? desk = null, double width = 1180, double height = 770, bool dark = false, bool scan = true)
{
    desk ??= new FakeDesk();
    Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    var pictures = new Pictures(() => wallpaper);
    await pictures.LoadAsync();
    var window = new MainWindow(desk.Controller, pictures) { Width = width, Height = height, MayClose = true };
    window.Show();
    if (scan)
    {
        await desk.Controller.RefreshAsync();
    }

    Settle();
    return (desk, window);
}

async Task<(FakeDesk Desk, SettingsWindow Window)> OpenSettings(
    SettingsSection section, FakeDesk? desk = null, double width = 860, double height = 700, bool dark = false)
{
    desk ??= new FakeDesk();
    Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    await desk.Controller.RefreshAsync();
    var window = new SettingsWindow(desk.Settings, desk) { Width = width, Height = height };
    window.Show(section);
    Settle();
    return (desk, window);
}

async Task<(FakeDesk Desk, TrayPanel Panel)> OpenPanel(FakeDesk? desk = null, bool dark = false)
{
    desk ??= new FakeDesk();
    Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    var pictures = new Pictures(() => wallpaper);
    await pictures.LoadAsync();
    await desk.Controller.RefreshAsync();
    var panel = new TrayPanel(desk.Controller, pictures);
    panel.Toggle();
    Settle();
    return (desk, panel);
}

// Finds a control on whichever page is showing.
static T Get<T>(Window window, string name) where T : Control =>
    window.GetVisualDescendants().OfType<T>().First(item => item.Name == name);

static Button Labelled(Window window, string text) =>
    window.GetVisualDescendants().OfType<Button>().First(item => item.Content as string == text && item.IsEffectivelyVisible);

static void Pick(ComboBox box, string text)
{
    box.SelectedItem = box.Items.First(item => item!.ToString() == text);
    Settle();
}

static void Settle()
{
    for (var index = 0; index < 3; index++)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}

static ScreenView Screen(MainWindow window, string id) =>
    window.GetVisualDescendants().OfType<ScreenView>().First(item => item.Model.Id == id);

static Button Slice(MainWindow window, string id, byte input) =>
    Screen(window, id).GetVisualDescendants().OfType<Button>().First(item => item.Tag is byte tag && tag == input);

static Point Middle(Window window, Visual item) =>
    item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;

static void Point(Window window, Visual item)
{
    window.MouseMove(Middle(window, item));
    Settle();
}

static void Click(Window window, Visual item)
{
    Point(window, item);
    window.MouseDown(Middle(window, item), MouseButton.Left);
    window.MouseUp(Middle(window, item), MouseButton.Left);
    Settle();
}

static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
{
    window.KeyPressQwerty(key, modifiers);
    window.KeyReleaseQwerty(key, modifiers);
    Settle();
}

static string Text(Window window, string name) => window.FindControl<TextBlock>(name)!.Text ?? "";

if (args is ["--pictures", var folder])
{
    Directory.CreateDirectory(folder);
    async Task Picture(string name, FakeDesk? desk = null, double width = 1180, double height = 770, bool dark = false,
        bool scan = true, Func<FakeDesk, MainWindow, Task>? act = null) => await Ui(async () =>
    {
        var (shown, window) = await Open(desk, width, height, dark, scan);
        if (act is not null)
        {
            await act(shown, window);
        }

        // Lets the opening fade finish.
        await Task.Delay(200);
        Settle();
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
        window.Close();
    });

    Task Over(FakeDesk _, MainWindow window) { Point(window, Slice(window, "pl", 17)); return Task.CompletedTask; }
    await Picture("1-open", act: Over);
    await Picture("2-rest-dark", dark: true);
    await Picture("3-portrait-1440", width: 1440, height: 900, act: (_, window) => { Point(window, Slice(window, "e", 3)); return Task.CompletedTask; });
    await Picture("4-small", width: 900, height: 600, act: (_, window) => { Point(window, Slice(window, "vg", 17)); return Task.CompletedTask; });
    await Picture("5-refused", new FakeDesk { Refuses = "vg" }, act: async (desk, window) => { await desk.Controller.MoveAllAsync("other"); Settle(); });
    await Picture("6-away", new FakeDesk { OtherIsOn = false }, act: async (desk, _) => await desk.Controller.SwitchAsync("pl", 17));
    var silent = new FakeDesk(isPrivate: true);
    silent.Change("vg", item => item with { DdcAvailable = false });
    silent.Change("e", item => item with { DdcAvailable = false });
    await Picture("7-silent", silent, dark: true);
    var none = new FakeDesk();
    none.Unplug();
    await Picture("8-none", none);
    await Picture("9-looking", scan: false);
    await Picture("10-keyboard", act: (_, window) => { Press(window, PhysicalKey.Tab); Press(window, PhysicalKey.Tab); Press(window, PhysicalKey.Tab); return Task.CompletedTask; });

    async Task Page(string name, SettingsSection section, FakeDesk? desk = null, double width = 860, double height = 760,
        bool dark = false, Action<SettingsWindow>? act = null) => await Ui(async () =>
    {
        var (_, window) = await OpenSettings(section, desk, width, height, dark);
        act?.Invoke(window);
        await Task.Delay(300);
        Settle();
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
        window.Close();
    });
    async Task Tray(string name, FakeDesk? desk = null, bool dark = false, Func<FakeDesk, Task>? act = null) => await Ui(async () =>
    {
        var (shown, panel) = await OpenPanel(desk, dark);
        if (act is not null)
        {
            await act(shown);
        }

        await Task.Delay(100);
        Settle();
        panel.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
        panel.Close();
    });

    await Page("s1-general", SettingsSection.General, new FakeDesk { StartupProblem = "Moniswitch 0.2.0 keeps this setting until this version replaces it." });
    await Page("s1-general-dark", SettingsSection.General, new FakeDesk(isPrivate: true), dark: true, act: window =>
    {
        Click(window, Get<Button>(window, "Record"));
        Press(window, PhysicalKey.M);
    });
    await Page("s2-keyboard", SettingsSection.Keyboard);
    await Page("s2-keyboard-off-mac", SettingsSection.Keyboard, new FakeDesk(sharing: false, isPrivate: true), dark: true,
        act: window => Get<RadioButton>(window, "Mac").IsChecked = true);
    await Page("s3-routes", SettingsSection.Routes, act: window => Click(window, Labelled(window, "Edit")));
    var bare = new FakeDesk();
    bare.Store.Current.Profiles.Clear();
    await Page("s3-routes-none", SettingsSection.Routes, bare);
    await Page("s4-canvas", SettingsSection.Canvas, height: 900);
    await Page("s4-canvas-small-dark", SettingsSection.Canvas, new FakeDesk { CanvasError = "Fill in the Linux computer's address and user name first." },
        720, 480, dark: true, act: window =>
        {
            Get<ScrollViewer>(window, "Scroller").Offset = new Vector(0, 420);
            Settle();
            Click(window, Get<Button>(window, "Start"));
        });
    await Tray("t1-panel");
    await Tray("t2-panel-dark-away", dark: true, act: async desk => await desk.Controller.MoveAllAsync("other"));
    await Tray("t3-panel-none", none);
    await Picture("u1-desk", new FakeDesk(unix: true));
    await Page("u2-general", SettingsSection.General, new FakeDesk(unix: true));
    await Page("u2-general-small-dark", SettingsSection.General, new FakeDesk(unix: true, isPrivate: true), 720, 480, dark: true);
    await Page("u3-keyboard", SettingsSection.Keyboard, new FakeDesk(unix: true));
    await Page("u3-keyboard-asking", SettingsSection.Keyboard, new FakeDesk(sharing: true, unix: true)
        { OtherIsOn = false, Applicant = new Applicant("studio-pc", "SHA256:" + string.Concat(Enumerable.Repeat("3FA9C2D481", 7))[..64]) });
    await Page("u3-keyboard-small-dark", SettingsSection.Keyboard, new FakeDesk(sharing: true, unix: true, isPrivate: true)
        { Problem = "This desktop does not let Moniswitch hold the keyboard. Hyprland, Sway, KDE and X11 do" }, 720, 480, dark: true);
    await Page("u2-general-sharing", SettingsSection.General, new FakeDesk(sharing: true, unix: true));
    await Tray("u4-panel", new FakeDesk(unix: true));
    return 0;
}

return await RunAsync(
[
    new("a click changes that screen once", () => Ui(async () =>
    {
        var (desk, window) = await Open();
        Click(window, Slice(window, "vg", 17));
        Equal("vg:17", string.Join(" ", desk.Switches));
        window.Close();
    })),
    new("the computer already on a screen can be asked for again", () => Ui(async () =>
    {
        var (desk, window) = await Open();
        Click(window, Slice(window, "vg", 15));
        Equal("vg:15", string.Join(" ", desk.Switches));
        window.Close();
    })),
    new("Tab, an arrow and Enter do the same as a click", () => Ui(async () =>
    {
        var (desk, window) = await Open();
        for (var index = 0; index < 8 && !Screen(window, "vg").IsOpen; index++)
        {
            Press(window, PhysicalKey.Tab);
        }

        True(Screen(window, "vg").IsOpen, "Tab never opened the screen");
        Press(window, PhysicalKey.ArrowRight);
        Press(window, PhysicalKey.Enter);
        Equal("vg:17", string.Join(" ", desk.Switches));
        True(Screen(window, "vg").IsOpen, "the focus was lost after switching");
        Press(window, PhysicalKey.Tab);
        True(Screen(window, "pl").IsOpen && !Screen(window, "vg").IsOpen, "one more Tab did not reach the next screen");
        window.Close();
    })),
    new("the first tap opens a screen and changes nothing", () => Ui(async () =>
    {
        var (desk, window) = await Open();
        var at = Middle(window, Slice(window, "vg", 17));
        void Tap() { var finger = window.TouchBegin(at); window.TouchEnd(finger, at); Settle(); }
        Tap();
        Equal(0, desk.Switches.Count);
        True(Screen(window, "vg").IsOpen, "the tap did not open the screen");
        Tap();
        Equal("vg:17", string.Join(" ", desk.Switches));
        window.Close();
    })),
    new("leaving a screen closes it, also after a click", () => Ui(async () =>
    {
        var (_, window) = await Open();
        Click(window, Slice(window, "vg", 17));
        window.MouseMove(new Point(5, 760));
        Settle();
        True(!Screen(window, "vg").IsOpen, "the screen stayed open");
        window.Close();
    })),
    new("a refusal says why and stays until dismissed", () => Ui(async () =>
    {
        var (desk, window) = await Open(new FakeDesk { Refuses = "vg" });
        Click(window, Slice(window, "vg", 17));
        True(Text(window, "Message").Contains("stayed on DisplayPort 1"), Text(window, "Message"));
        desk.Refuses = null;
        Click(window, window.FindControl<Button>("Retry")!);
        Equal("", Text(window, "Message"));
        Equal("vg:17 vg:17", string.Join(" ", desk.Switches));
        window.Close();
    })),
    new("nothing can be clicked while a switch runs", () => Ui(async () =>
    {
        var (desk, window) = await Open();
        var gate = desk.Gate = new TaskCompletionSource();
        Click(window, Slice(window, "vg", 17));
        Equal("Switching", Text(window, "Heading"));
        Click(window, Slice(window, "pl", 17));
        gate.SetResult();
        await Task.Delay(50);
        Settle();
        Equal("vg:17", string.Join(" ", desk.Switches));
        window.Close();
    })),
    new("the main button moves both screens with a known cable", () => Ui(async () =>
    {
        var (desk, window) = await Open();
        Click(window, window.FindControl<Button>("MoveAll")!);
        Equal("pl:17 vg:17", string.Join(" ", desk.Switches));
        Equal("Move everything to this PC", window.FindControl<Button>("MoveAll")!.Content as string);
        Equal("Your keyboard and mouse are on Linux PC.", Text(window, "KeyboardText"));
        window.Close();
    })),
    new("connected is only said when it is", () => Ui(async () =>
    {
        var (_, window) = await Open(new FakeDesk { OtherIsOn = false });
        Equal("Your keyboard and mouse are here. Linux PC is not connected.", Text(window, "KeyboardText"));
        window.Close();
    })),
    new("a message does not move the screens", () => Ui(async () =>
    {
        var (desk, window) = await Open(new FakeDesk { OtherIsOn = false }, 900, 600);
        var before = Middle(window, Screen(window, "pl"));
        await desk.Controller.SwitchAsync("pl", 17);
        Settle();
        True(Text(window, "Message").Length > 0, "no message");
        Equal(before, Middle(window, Screen(window, "pl")));
        window.Close();
    })),
    new("a shortcut is recorded from the keys pressed", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General);
        Click(window, Get<Button>(window, "Record"));
        True(desk.Controller.IsRecordingShortcut, "the old shortcut still switches screens");
        Press(window, PhysicalKey.J, RawInputModifiers.Shift);
        True(Get<TextBlock>(window, "ShortcutProblem").Text!.Contains("Ctrl or Alt"), "a capital letter was taken");
        True(desk.Controller.IsRecordingShortcut, "recording stopped after a refusal");
        Press(window, PhysicalKey.F5, RawInputModifiers.Control | RawInputModifiers.Shift);
        Equal("Ctrl + Shift + F5", desk.Binding?.DisplayText);
        True(!desk.Controller.IsRecordingShortcut, "recording never ended");
        window.Close();
    })),
    new("Tab, Space and Enter can be part of a shortcut", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General);
        foreach (var (key, name) in new[] { (PhysicalKey.Tab, "Tab"), (PhysicalKey.Space, "Space"), (PhysicalKey.Enter, "Enter") })
        {
            Click(window, Get<Button>(window, "Record"));
            Press(window, key, RawInputModifiers.Control | RawInputModifiers.Alt);
            Equal($"Ctrl + Alt + {name}", desk.Binding?.DisplayText);
        }

        window.Close();
    })),
    new("Esc, another page and closing all end the recording", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General);
        Click(window, Get<Button>(window, "Record"));
        Press(window, PhysicalKey.Escape);
        True(!desk.Controller.IsRecordingShortcut && window.IsVisible, "Esc");
        Click(window, Get<Button>(window, "Record"));
        window.Show(SettingsSection.Routes);
        Settle();
        True(!desk.Controller.IsRecordingShortcut, "another page");
        window.Show(SettingsSection.General);
        Settle();
        Click(window, Get<Button>(window, "Record"));
        window.Close();
        True(!desk.Controller.IsRecordingShortcut, "closing");
        Equal(null, desk.Binding);
    })),
    new("opening every page changes nothing", () => Ui(async () =>
    {
        var desk = new FakeDesk();
        desk.Store.Save();
        var before = File.ReadAllText(desk.Store.FilePath);
        var (_, window) = await OpenSettings(SettingsSection.General, desk);
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            window.Show(section);
            Settle();
        }

        window.Close();
        Equal(before, File.ReadAllText(desk.Store.FilePath));
        Equal(0, desk.Switches.Count);
    })),
    new("another main screen comes with its cables", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General);
        Pick(Get<ComboBox>(window, "MainScreen"), "P2419H");
        Equal("vg 15 17", Main(desk));
        Pick(Get<ComboBox>(window, "MainScreen"), "E2216H");
        // Nothing there is matched to the other computer yet, so a guess is offered.
        Equal("e 15 1", Main(desk));
        Pick(Get<ComboBox>(window, "There"), "DVI 1");
        Equal("e 15 3", Main(desk));
        Equal(0, desk.Switches.Count);
        window.Close();
    })),
    new("scrolling or arrows over a closed list choose nothing", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General);
        foreach (var name in new[] { "MainScreen", "Here", "There" })
        {
            var box = Get<ChoiceBox>(window, name);
            box.Focus();
            window.MouseWheel(Middle(window, box), new Vector(0, -1));
            Press(window, PhysicalKey.End);
            Equal("pl 15 17", Main(desk));
            Press(window, PhysicalKey.ArrowDown);
            True(box.IsDropDownOpen, $"{name} did not open");
            Press(window, PhysicalKey.Escape);
            Equal("pl 15 17", Main(desk));
        }

        window.Close();
    })),
    new("a wrongly matched cable can be put right on a new main screen", () => Ui(async () =>
    {
        var desk = new FakeDesk();
        var (_, window) = await OpenSettings(SettingsSection.General, desk);
        // Settings is on this screen, which shows this computer on DisplayPort 1.
        var bounds = window.Screens.ScreenFromWindow(window)!.Bounds;
        var index = desk.Connected.FindIndex(item => item.Id == "vg");
        desk.Connected[index] = desk.Connected[index] with
        {
            Bounds = new System.Drawing.Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height)
        };
        desk.Store.Current.SetOwner("vg", 15, "other");
        desk.Store.Current.SetOwner("vg", 17, "this");
        desk.Controller.Commit();
        Settle();
        Pick(Get<ComboBox>(window, "MainScreen"), "P2419H");
        Equal("pl 15 17", Main(desk));
        True(Get<TextBlock>(window, "MainProblem").Text!.Contains("DisplayPort 1"), "it was not refused");
        Pick(Get<ComboBox>(window, "Here"), "DisplayPort 1");
        Equal("vg 15 17", Main(desk));
        Equal(null, Get<TextBlock>(window, "MainProblem").Text);
        window.Close();
    })),
    new("taking the other computer's cable swaps the two", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General);
        Pick(Get<ComboBox>(window, "Here"), "HDMI 1");
        Equal("pl 17 15", Main(desk));
        Equal("DisplayPort 1", Get<ComboBox>(window, "There").SelectedItem?.ToString());
        window.Close();
    })),
    new("typing a name saves it, and the click that ends the typing still counts", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.Routes);
        Click(window, Labelled(window, "Edit"));
        var box = window.GetVisualDescendants().OfType<TextBox>().First(item => item.IsEffectivelyVisible);
        box.Focus();
        box.SelectAll();
        window.KeyTextInput("Zebra");
        Click(window, Labelled(window, "Delete route"));
        Equal("Work,Zebra", string.Join(",", desk.Store.Current.Profiles.Select(item => item.Name).Order()));
        Click(window, Labelled(window, "Click again to delete"));
        Equal("Work", string.Join(",", desk.Store.Current.Profiles.Select(item => item.Name)));
        window.Close();
    })),
    new("a new route opens ready to be named", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.Routes);
        Click(window, Get<Button>(window, "Add"));
        window.KeyTextInput("Evening");
        Press(window, PhysicalKey.Enter);
        var route = desk.Store.Current.Profiles.Single(item => item.Name == "Evening");
        Equal(3, route.Assignments.Count);
        var box = window.GetVisualDescendants().OfType<ComboBox>().First(item => item.IsEffectivelyVisible);
        Pick(box, "Leave as it is");
        Equal(2, route.Assignments.Count);
        Equal(0, desk.Switches.Count);
        window.Close();
    })),
    new("private view covers route names and addresses", () => Ui(async () =>
    {
        var (_, window) = await OpenSettings(SettingsSection.Routes, new FakeDesk(isPrivate: true));
        True(!Words(window).Contains("Work"), "a route name is readable");
        window.Show(SettingsSection.Canvas);
        Settle();
        Equal('•', Get<TextBox>(window, "Host").PasswordChar);
        Click(window, Get<Button>(window, "Details"));
        Equal(default, Get<TextBox>(window, "Host").PasswordChar);
        window.Close();
    })),
    new("sharing is saved, and what is wrong with it is said", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.Keyboard, new FakeDesk(sharing: false));
        Get<RadioButton>(window, "Mac").IsChecked = true;
        Equal("mac-pc", Get<TextBox>(window, "OtherName").Text);
        Get<TextBox>(window, "Deskflow").Text = "";
        Get<TextBox>(window, "OtherName").Text = "windows-pc";
        Click(window, Get<Button>(window, "Save"));
        True(Get<TextBlock>(window, "Problem").Text!.Contains("different"), "two equal names were taken");
        Get<TextBox>(window, "OtherName").Text = "mac-pc";
        Click(window, Get<Button>(window, "Save"));
        await Task.Delay(100);
        Settle();
        Equal("True MacOS", $"{desk.Store.Current.InputSharing.Enabled} {desk.Store.Current.InputSharing.RemotePlatform}");
        Click(window, Get<Button>(window, "TurnOff"));
        await Task.Delay(100);
        Equal(false, desk.Store.Current.InputSharing.Enabled);
        window.Close();
    })),
    new("LAN Canvas starts, stops and says why not", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.Canvas, height: 1000);
        Get<TextBox>(window, "Host").Text = "box.local";
        Get<TextBox>(window, "User").Text = "me";
        Pick(Get<ComboBox>(window, "Target"), "U2720Q");
        Click(window, Get<Button>(window, "Start"));
        Equal("box.local pl 60000", $"{desk.Store.Current.LanCanvas.LinuxHost} {desk.Store.Current.LanCanvas.DisplayTarget} {desk.Store.Current.LanCanvas.BitrateKbps}");
        Equal("Stop LAN Canvas", Get<Button>(window, "Start").Content as string);
        Click(window, Get<Button>(window, "Start"));
        await desk.StartAsync();
        Settle();
        Equal("LAN Canvas: On", Get<TextBlock>(window, "State").Text);
        await desk.StopAsync();
        Settle();
        desk.CanvasError = "No.";
        Click(window, Get<Button>(window, "Start"));
        Equal("No.", Get<TextBlock>(window, "Problem").Text);
        window.Close();
    })),
    new("the panel moves everything and changes one screen", () => Ui(async () =>
    {
        var (desk, panel) = await OpenPanel();
        Button Row(string id) => panel.GetVisualDescendants().OfType<Button>().First(item => item.Classes.Contains("row") && item.Tag as string == id);
        True(Row("this").Classes.Contains("keyboard") && !Row("other").Classes.Contains("keyboard"), "the keyboard is on the wrong row");
        Click(panel, Row("other"));
        Equal("pl:17 vg:17", string.Join(" ", desk.Switches));
        True(Row("other").Classes.Contains("keyboard"), "the row did not follow the keyboard");
        var mini = panel.GetVisualDescendants().OfType<Button>().First(item => item.Classes.Contains("mini") && item.Tag as string == "e");
        ((MenuItem)((MenuFlyout)mini.Flyout!).Items[1]!).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Equal(3, desk.Switches.Count);
        True(desk.Switches[2].StartsWith("e:"), desk.Switches[2]);
        Press(panel, PhysicalKey.Escape);
        True(!panel.IsVisible, "Esc left it open");
        panel.Close();
    })),
    new("a second click on the tray icon closes the panel", () => Ui(async () =>
    {
        var (_, panel) = await OpenPanel();
        panel.Toggle();
        True(!panel.IsVisible, "it stayed open");
        // The same click can reach the icon after the panel has already closed.
        panel.Toggle();
        True(!panel.IsVisible, "it opened again");
        await Task.Delay(350);
        panel.Toggle();
        True(panel.IsVisible, "it no longer opens");
        panel.Close();
    })),
    new("the tray menu has everything 0.2.0's had", () => Ui(async () =>
    {
        var desk = new FakeDesk();
        await desk.Controller.RefreshAsync();
        var menu = TrayMenu.Build(desk.Controller, desk, new TrayActions(() => { }, _ => { }, () => { }));
        var text = TrayMenu.Describe(menu);
        foreach (var expected in new[] { "Open Moniswitch", "Swap the main screen (Ctrl + Alt + M)", "P2419H", "This PC, DisplayPort 1|True|True",
                     "Main screen", "Everything here", "LAN Canvas", "Start", "Your keyboard and mouse are on this PC.", "Scan again", "Exit" })
        {
            True(text.Contains(expected), $"{expected} is missing");
        }

        menu.First(item => item.Text == "Main screen").Items![0].Run!();
        Equal("vg 15 17", Main(desk));
        menu.First(item => item.Text == "Screens").Items![0].Items![1].Run!();
        Equal("vg:17", string.Join(" ", desk.Switches));
        True(TrayMenu.Describe(TrayMenu.Build(desk.Controller, desk, new TrayActions(() => { }, _ => { }, () => { }))) != text, "the menu would stay old");
        Equal(menu.Count, TrayMenu.ToNative(menu).Items.Count);

        desk.Store.Current.PrivacyView = true;
        text = TrayMenu.Describe(TrayMenu.Build(desk.Controller, desk, new TrayActions(() => { }, _ => { }, () => { })));
        True(!text.Contains("P2419H") && !text.Contains("Everything here"), "private view shows names");
    })),
    new("without keyboard sharing nothing claims to know where the keyboard is", () => Ui(async () =>
    {
        var (desk, window) = await Open(new FakeDesk(unix: true));
        Equal("From here only the picture moves. Your keyboard and mouse stay where they are.", Text(window, "KeyboardText"));
        True(!window.FindControl<Border>("KeyboardThumb")!.IsVisible, "a computer is shown as having the keyboard");
        True(!window.FindControl<StackPanel>("Shortcut")!.IsVisible, "a shortcut is promised that nobody listens for");
        window.Close();

        var (_, panel) = await OpenPanel(new FakeDesk(unix: true));
        True(!panel.GetVisualDescendants().OfType<Button>().Any(item => item.Classes.Contains("keyboard")), "the panel names a holder");
        panel.Close();

        var text = TrayMenu.Describe(TrayMenu.Build(desk.Controller, null, new TrayActions(() => { }, _ => { }, () => { })));
        True(text.Contains("Swap the main screen|") && !text.Contains("LAN Canvas"), text);
    })),
    new("where the desktop listens, Settings gives the command for it", () => Ui(async () =>
    {
        var (_, window) = await OpenSettings(SettingsSection.General, new FakeDesk(unix: true));
        True(!Get<Button>(window, "Record").IsEffectivelyVisible, "a shortcut could be recorded");
        Equal("'/opt/moniswitch/Moniswitch' --swap", Get<TextBox>(window, "SwapCommand").Text);
        Click(window, Get<Button>(window, "CopyCommand"));
        Equal("Copied", Get<Button>(window, "CopyCommand").Content as string);
        Equal("Open when I log in", Get<CheckBox>(window, "Startup").Content as string);
        window.Show(SettingsSection.Keyboard);
        Settle();
        True(Get<Button>(window, "Save").IsEffectivelyVisible, "sharing cannot be turned on");
        True(!Get<TextBox>(window, "Deskflow").IsEffectivelyVisible, "it asks for a program it does not use");
        window.Close();
    })),
    new("a Linux PC or Mac can send its keyboard, and only to a computer someone allowed", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.Keyboard, new FakeDesk(unix: true));
        Get<RadioButton>(window, "Windows").IsChecked = true;
        Click(window, Get<Button>(window, "Save"));
        True(desk.Store.Current.InputSharing is { Enabled: true, RemotePlatform: RemotePlatform.Windows }, "sharing did not turn on");
        True(!Get<StackPanel>(window, "Asking").IsVisible, "nobody asked yet");
        var asking = new Applicant("studio-pc", "SHA256:AB12");
        desk.Applicant = asking;
        desk.Controller.ShowLink();
        Settle();
        True(Words(window).Contains("studio-pc wants your keyboard") && Words(window).Contains("SHA256:AB12"), Words(window));
        // Someone else asks between the look and the click.
        desk.Applicant = new Applicant("stranger", "SHA256:FFFF");
        Click(window, Get<Button>(window, "Allow"));
        Equal(asking, desk.Allowed);
        window.Show(SettingsSection.General);
        Settle();
        True(Get<Button>(window, "Record").IsEffectivelyVisible, "the way back cannot be chosen");
        window.Close();
    })),
    new("private view covers the folder in the command, and Copy still gives it", () => Ui(async () =>
    {
        var (desk, window) = await OpenSettings(SettingsSection.General, new FakeDesk(unix: true, isPrivate: true));
        Equal('•', Get<TextBox>(window, "SwapCommand").PasswordChar);
        Click(window, Get<Button>(window, "CopyCommand"));
        Equal("'/opt/moniswitch/Moniswitch' --swap", await window.Clipboard!.TryGetTextAsync());
        desk.Settings.SetPrivateView(false);
        Settle();
        Equal(default, Get<TextBox>(window, "SwapCommand").PasswordChar);
        window.Close();
    })),
    new("Settings leaves out LAN Canvas where there is none", () => Ui(async () =>
    {
        var desk = new FakeDesk(unix: true);
        var window = new SettingsWindow(desk.Settings, null);
        window.Show(SettingsSection.Routes);
        Settle();
        Equal(3, Get<ListBox>(window, "Sections").Items.Count);
        window.Close();
        await Task.CompletedTask;
    }))
]);

static string Main(FakeDesk desk) =>
    $"{desk.Store.Current.QuickToggleMonitorId} {desk.Store.Current.QuickToggleInputA} {desk.Store.Current.QuickToggleInputB}";

static string Words(Window window) =>
    string.Join("\n", window.GetVisualDescendants().OfType<TextBlock>().Select(item => item.Text));

internal static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
