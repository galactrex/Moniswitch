// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Moniswitch.Core;

namespace Moniswitch.App;

/// <summary>
/// One monitor. It shows the computer it is on, and opens into every computer
/// it can show when someone points at it, tabs to it or taps it.
/// </summary>
public sealed class ScreenView : Grid
{
    public const double CaptionHeight = 34;

    private static readonly IBrush Shade = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0.45, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#00121C33"), 0), new GradientStop(Color.Parse("#A8121C33"), 1) }
    };

    private readonly Panel _whole = new();
    private readonly UniformGrid _slices = new() { Opacity = 0, ColumnSpacing = 3, RowSpacing = 3 };
    private readonly TextBlock _name = new() { FontSize = 14, FontWeight = FontWeight.Medium };
    private readonly TextBlock _input = new() { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right };
    private AppSettings? _settings;
    private bool _pointerInside;
    private bool _keyboardInside;
    private bool _tapped;
    private bool _canSwitch;

    public ScreenView(ScreenModel model)
    {
        Model = model;
        RowDefinitions = new RowDefinitions($"*,{CaptionHeight}");
        KeyboardNavigation.SetTabNavigation(_slices, KeyboardNavigationMode.Once);
        _slices.Transitions =
            [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(120) }];

        var glass = new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = new Panel { Children = { _whole, _slices } } };
        var bezel = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(6), Child = glass };
        bezel.Bind(Border.BackgroundProperty, bezel.GetResourceObservable("Bezel"));
        bezel.Bind(Border.BoxShadowProperty, bezel.GetResourceObservable("ScreenShadow"));
        Children.Add(bezel);

        _input.Bind(TextBlock.ForegroundProperty, _input.GetResourceObservable("Muted"));
        _input.TextTrimming = _name.TextTrimming = TextTrimming.CharacterEllipsis;
        var caption = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(3, 0),
            VerticalAlignment = VerticalAlignment.Bottom,
            Children = { _name, _input }
        };
        SetColumn(_input, 1);
        SetRow(caption, 1);
        Children.Add(caption);

        // Hides the whole picture, which would show through the gaps.
        _slices.Bind(BackgroundProperty, _slices.GetResourceObservable("Bezel"));
        _slices.AddHandler(GotFocusEvent, (_, args) =>
        {
            // A mouse click focuses too; without this the screen would stay open after it.
            _keyboardInside = args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
            Refresh();
        });
        _slices.AddHandler(LostFocusEvent, (_, _) => { _keyboardInside = _tapped = false; Refresh(); });
    }

    public event Action<byte>? SwitchRequested;
    public event Action<byte, string?>? MatchRequested;
    public event Action? MainRequested;

    public ScreenModel Model { get; private set; }
    public bool IsOpen => Model.Answers && _canSwitch && (_pointerInside || _keyboardInside || _tapped);

    public void Show(ScreenModel model, AppSettings settings, Pictures pictures, bool canSwitch)
    {
        var focused = _slices.Children.FirstOrDefault(item => item.IsKeyboardFocusWithin) as Button;
        Model = model;
        _settings = settings;
        _canSwitch = canSwitch;
        _name.Text = model.IsMain ? $"{model.Name}, main screen" : model.Name;
        _input.Text = model.Answers ? model.Current?.InputName ?? "" : "";

        _whole.Children.Clear();
        _whole.Children.Add(model.Answers
            ? Face(pictures, model.Current?.Computer, model.Current?.Computer?.Name ?? model.Current?.InputName ?? "Input unknown", null, 19)
            : NotAnswering());

        // Four or more cables would be too narrow side by side.
        var portrait = model.Bounds.Height > model.Bounds.Width;
        _slices.Columns = portrait ? 1 : model.Choices.Count > 3 ? (model.Choices.Count + 1) / 2 : 0;
        _slices.Rows = portrait ? 0 : model.Choices.Count > 3 ? 2 : 1;
        _slices.Children.Clear();
        foreach (var choice in model.Answers ? model.Choices : [])
        {
            _slices.Children.Add(Slice(choice, pictures));
        }

        if (focused?.Tag is byte input)
        {
            _slices.Children.OfType<Button>().FirstOrDefault(item => item.Tag is byte tag && tag == input)
                ?.Focus(_keyboardInside ? NavigationMethod.Directional : NavigationMethod.Pointer);
        }

        Refresh();
    }

    protected override void OnPointerEntered(PointerEventArgs args)
    {
        base.OnPointerEntered(args);
        // A finger has no hover. Its first tap opens the screen, the second one chooses.
        _pointerInside = args.Pointer.Type != PointerType.Touch;
        Refresh();
    }

    protected override void OnPointerExited(PointerEventArgs args)
    {
        base.OnPointerExited(args);
        _pointerInside = false;
        Refresh();
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        var buttons = _slices.Children.OfType<Button>().ToArray();
        var at = Array.FindIndex(buttons, item => item.IsFocused);
        var step = args.Key switch { Key.Right or Key.Down => 1, Key.Left or Key.Up => -1, _ => 0 };
        if (at < 0 || step == 0)
        {
            return;
        }

        buttons[(at + step + buttons.Length) % buttons.Length].Focus(NavigationMethod.Directional);
        args.Handled = true;
    }

    private void Refresh() => _slices.Opacity = IsOpen ? 1 : 0;

    private Button Slice(Choice choice, Pictures pictures)
    {
        var title = choice.Computer?.Name ?? choice.InputName;
        var note = choice.IsCurrent ? "On now" : choice.Computer is null ? "Not matched" : choice.InputName;
        var button = new Button { Classes = { "slice" }, Tag = choice.Input, Content = Face(pictures, choice.Computer, title, note, 17) };
        AutomationProperties.SetName(button, choice.IsCurrent
            ? $"{Model.Name}: {title}, on now"
            : $"{Model.Name}: change to {title}{(choice.Computer is null ? "" : $", {choice.InputName}")}");
        button.Click += (_, _) =>
        {
            if (!IsOpen)
            {
                _tapped = _canSwitch;
                Refresh();
            }
            else
            {
                // Also for the computer that is on now: the monitor's own buttons
                // may have changed it since the last scan.
                SwitchRequested?.Invoke(choice.Input);
            }
        };
        button.ContextMenu = Menu(choice);
        return button;
    }

    private ContextMenu Menu(Choice choice)
    {
        var menu = new ContextMenu();
        foreach (var computer in _settings!.Computers)
        {
            var item = new MenuItem
            {
                Header = $"{choice.InputName} is {computer.Name}",
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = choice.Computer?.Id == computer.Id
            };
            item.Click += (_, _) => MatchRequested?.Invoke(choice.Input, computer.Id);
            menu.Items.Add(item);
        }

        // The main screen's two cables carry the shortcut, so they always belong to someone.
        if (!Model.IsMain && choice.Computer is not null)
        {
            var none = new MenuItem { Header = $"{choice.InputName} is not one of these" };
            none.Click += (_, _) => MatchRequested?.Invoke(choice.Input, null);
            menu.Items.Add(none);
        }

        if (!Model.IsMain)
        {
            var main = new MenuItem { Header = "Use this as the main screen" };
            main.Click += (_, _) => MainRequested?.Invoke();
            menu.Items.Add(new Separator());
            menu.Items.Add(main);
        }

        return menu;
    }

    private static Panel Face(Pictures pictures, Computer? computer, string title, string? note, double size)
    {
        var text = new StackPanel { Margin = new Thickness(14, 0, 8, 12), VerticalAlignment = VerticalAlignment.Bottom };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = size,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (note is not null)
        {
            text.Children.Add(new TextBlock
            {
                Text = note, FontSize = 13, FontWeight = FontWeight.Medium, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap
            });
        }

        var face = new Panel { Background = pictures.For(computer) };
        if (pictures.HasPicture(computer))
        {
            face.Children.Add(new Border { Background = Shade });
        }

        // A small window leaves little room beside the text.
        face.SizeChanged += (_, args) =>
        {
            var narrow = args.NewSize.Width < 130;
            text.Margin = narrow ? new Thickness(8, 0, 4, 8) : new Thickness(14, 0, 8, 12);
            ((TextBlock)text.Children[0]).FontSize = narrow ? 14 : size;
        };
        face.Children.Add(text);
        return face;
    }

    private static Panel NotAnswering() => new()
    {
        Background = new SolidColorBrush(Color.Parse("#10151F")),
        Children =
        {
            new StackPanel
            {
                Margin = new Thickness(14, 0, 14, 12),
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Bottom,
                Children =
                {
                    new TextBlock { Text = "Not answering", FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                    new TextBlock
                    {
                        Text = "Turn on DDC/CI with the monitor's own buttons, then scan again.",
                        FontSize = 13, Foreground = new SolidColorBrush(Color.Parse("#C3CBD8")), TextWrapping = TextWrapping.Wrap
                    }
                }
            }
        }
    };
}
