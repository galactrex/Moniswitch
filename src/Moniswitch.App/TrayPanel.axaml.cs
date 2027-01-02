// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Moniswitch.Core;

namespace Moniswitch.App;

/// <summary>The small desk above the tray icon.</summary>
public sealed partial class TrayPanel : Window
{
    private const double Shadow = 16;
    private const double DeskWidth = 262;
    private const double DeskHeight = 126;
    private readonly DeskController _desk;
    private readonly Pictures _pictures;
    private long _hiddenAt = long.MinValue / 2;

    public TrayPanel(DeskController desk, Pictures pictures)
    {
        _desk = desk;
        _pictures = pictures;
        InitializeComponent();
        Open.Click += (_, _) => { Hide(); OpenRequested?.Invoke(); };
        Settings.Click += (_, _) => { Hide(); SettingsRequested?.Invoke(); };
        Deactivated += (_, _) => HidePanel();
        SizeChanged += (_, _) => Place();
        _desk.Changed += Render;
        Render();
    }

    public event Action? OpenRequested;
    public event Action? SettingsRequested;

    /// <summary>What a click on the tray icon does.</summary>
    public void Toggle()
    {
        // The click that closes the panel first takes the focus away from it.
        if (IsVisible || Environment.TickCount64 - _hiddenAt < 300)
        {
            HidePanel();
            return;
        }

        Render();
        Show();
        Place();
        Activate();
        _ = LoadPicturesAsync();
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.Key == Key.Escape)
        {
            HidePanel();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs args)
    {
        // Alt+F4. A closed window cannot be shown again.
        if (args is { IsProgrammatic: false, CloseReason: WindowCloseReason.WindowClosing })
        {
            args.Cancel = true;
            HidePanel();
        }

        base.OnClosing(args);
    }

    protected override void OnClosed(EventArgs args)
    {
        _desk.Changed -= Render;
        base.OnClosed(args);
    }

    private void HidePanel()
    {
        if (IsVisible)
        {
            _hiddenAt = Environment.TickCount64;
            Hide();
        }
    }

    private async Task LoadPicturesAsync()
    {
        if (await _pictures.LoadAsync())
        {
            Render();
        }
    }

    /// <summary>Beside the taskbar, on whichever edge it is.</summary>
    private void Place()
    {
        if (Screens.Primary is not { } screen)
        {
            return;
        }

        var scale = screen.Scaling;
        var size = PixelSize.FromSize(Bounds.Size, scale);
        // The transparent rim holds the shadow and may lie over the edge.
        var rim = (int)((Shadow - 8) * scale);
        var area = screen.WorkingArea;
        Position = new PixelPoint(
            area.X > screen.Bounds.X ? area.X - rim : area.Right - size.Width + rim,
            area.Y > screen.Bounds.Y ? area.Y - rim : area.Bottom - size.Height + rim);
    }

    private void Render()
    {
        var settings = _desk.Store.Current;
        var screens = _desk.Screens;
        var idle = !_desk.IsSwitching && !_desk.IsScanning;
        ShowDesk(screens, idle);
        Desk.IsVisible = screens.Count > 0;
        Empty.IsVisible = screens.Count == 0;
        Empty.Margin = new Thickness(20, 24, 20, 20);
        Empty.Text = _desk.HasScanned && !_desk.IsScanning ? "No monitor was found." : "Looking for your monitors.";
        KeyboardText.Text = _desk.IsSwitching ? "Switching" : _desk.KeyboardSentence;

        var answering = screens.Where(item => item.Answers).ToArray();
        var holder = _desk.Keyboard == KeyboardPlace.There ? settings.OtherComputer : settings.ThisComputer;
        Computer[] computers = [.. settings.Computers.Where(computer =>
            answering.Any(screen => screen.Choices.Any(item => item.Computer?.Id == computer.Id)))];
        RowsLabel.IsVisible = Rows.IsVisible = computers.Length > 0;
        // Rows stay, so the keyboard focus does too.
        if (!Rows.Children.Select(item => item.Tag as string).SequenceEqual(computers.Select(item => item.Id)))
        {
            Rows.Children.Clear();
            foreach (var computer in computers)
            {
                var row = new Button { Classes = { "row" }, Tag = computer.Id };
                row.Click += (_, _) => _ = _desk.MoveAllAsync(computer.Id);
                Rows.Children.Add(row);
            }
        }

        foreach (var (row, computer) in Rows.Children.Cast<Button>().Zip(computers))
        {
            var here = answering.Count(item => item.Current?.Computer?.Id == computer.Id);
            var place = here == 0 ? "Not on a screen"
                : here == answering.Length ? "On every screen"
                : $"On {here} of {answering.Length} screens";
            var hasKeyboard = _desk.KnowsKeyboard && computer.Id == holder.Id;
            row.Content = Row(computer, place, hasKeyboard);
            row.Classes.Set("keyboard", hasKeyboard);
            row.IsEnabled = idle;
            AutomationProperties.SetName(row, $"Move everything to {computer.InSentence}. {place}" +
                (hasKeyboard ? ", has the keyboard" : ""));
        }
    }

    private void ShowDesk(IReadOnlyList<ScreenModel> screens, bool idle)
    {
        var places = DeskLayout.Arrange([.. screens.Select(item => item.Bounds)], DeskWidth, DeskHeight, 6, 0);
        if (!Desk.Children.Select(item => item.Tag as string).SequenceEqual(screens.Select(item => item.Id)))
        {
            Desk.Children.Clear();
            Desk.Children.AddRange(screens.Select(item => new Button { Classes = { "mini" }, Tag = item.Id }));
        }

        foreach (var ((button, screen), place) in Desk.Children.Cast<Button>().Zip(screens).Zip(places))
        {
            Canvas.SetLeft(button, place.X);
            Canvas.SetTop(button, place.Y);
            button.Width = place.Width;
            button.Height = place.Height;
            button.Content = new Border { Background = screen.Answers ? _pictures.For(screen.Current?.Computer) : Brushes.Transparent };
            button.IsEnabled = idle && screen.Answers;
            var shown = screen.Current?.Computer?.Name ?? screen.Current?.InputName;
            var text = !screen.Answers ? $"{screen.Name} is not answering" : shown is null ? screen.Name : $"{screen.Name} shows {shown}";
            ToolTip.SetTip(button, text);
            AutomationProperties.SetName(button, $"{text}. Change its computer");
            button.Flyout = Menu(screen);
        }
    }

    private MenuFlyout Menu(ScreenModel screen)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.Bottom };
        foreach (var choice in screen.Choices)
        {
            var item = new MenuItem
            {
                Header = choice.Computer is { } computer ? $"{computer.Name}, {choice.InputName}" : choice.InputName,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = choice.IsCurrent
            };
            item.Click += (_, _) => _ = _desk.SwitchAsync(screen.Id, choice.Input);
            menu.Items.Add(item);
        }

        return menu;
    }

    private Grid Row(Computer computer, string place, bool hasKeyboard)
    {
        var name = new TextBlock { Text = computer.Name, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var note = new TextBlock { Classes = { "help" }, Text = place };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, note } };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 12,
            Children = { new Border { Width = 48, Height = 30, CornerRadius = new CornerRadius(4), Background = _pictures.For(computer) }, words }
        };
        Grid.SetColumn(words, 1);
        if (hasKeyboard)
        {
            var icon = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M2,1 h18 a1.5,1.5 0 0 1 1.5,1.5 v9 a1.5,1.5 0 0 1 -1.5,1.5 h-18 a1.5,1.5 0 0 1 -1.5,-1.5 v-9 a1.5,1.5 0 0 1 1.5,-1.5 z M4,5 h1 M8,5 h1 M12,5 h1 M16.5,5 h1 M7,9.5 h8"),
                StrokeThickness = 1.5, StrokeLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center
            };
            icon.Bind(Shape.StrokeProperty, icon.GetResourceObservable("Ink"));
            Grid.SetColumn(icon, 2);
            grid.Children.Add(icon);
        }

        return grid;
    }
}
