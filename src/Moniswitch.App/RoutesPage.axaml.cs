// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Moniswitch.Core;

namespace Moniswitch.App;

public sealed partial class RoutesPage : SettingsPage
{
    private string? _open;

    public RoutesPage(SettingsController settings) : base(settings)
    {
        InitializeComponent();
        Add.Click += (_, _) =>
        {
            _open = Settings.AddRoute().Id;
            Refresh();
            Routes.Children.OfType<RouteView>().FirstOrDefault(item => item.Route.Id == _open)?.FocusName();
        };
    }

    protected override void Render()
    {
        var routes = Current.Profiles.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Title.Text = routes.Length == 0 ? "No saved routes yet" : "Saved routes";
        Help.Text = "A route remembers which computer each screen shows, so you can bring that back from the tray.";
        Add.IsEnabled = Desk.Screens.Any(item => item is { Answers: true, Current: not null });

        // Views stay when only a name or a cable changed. Replacing one would
        // swallow the click that ended the typing.
        var views = Routes.Children.OfType<RouteView>().ToList();
        if (!views.Select(item => item.Route).ToHashSet().SetEquals(routes))
        {
            Routes.Children.Clear();
            foreach (var route in routes)
            {
                var view = views.FirstOrDefault(item => item.Route == route) ?? new RouteView(Settings, route);
                view.Toggled -= Toggle;
                view.Toggled += Toggle;
                Routes.Children.Add(view);
            }
        }

        foreach (var view in Routes.Children.OfType<RouteView>())
        {
            view.Show(Array.IndexOf(routes, view.Route), view.Route.Id == _open);
        }
    }

    private void Toggle(RouteView view)
    {
        _open = _open == view.Route.Id ? null : view.Route.Id;
        Refresh();
    }
}

/// <summary>One saved route: a line, and its fields while it is open.</summary>
internal sealed class RouteView : StackPanel
{
    private sealed record Item(byte? Input, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly SettingsController _settings;
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _apply = new() { Classes = { "link" }, Content = "Switch to it", VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _edit = new() { Classes = { "link" }, Content = "Edit", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _fields = new() { Spacing = 14, Margin = new Thickness(0, 6, 0, 22) };
    private readonly TextBox _name = new();
    private readonly TextBlock _problem = new() { Classes = { "problem" } };
    private readonly StackPanel _screens = new() { Spacing = 10 };
    private readonly TextBlock _missing = new() { Classes = { "help" } };
    private readonly Button _delete = new() { Classes = { "danger" }, HorizontalAlignment = HorizontalAlignment.Right };
    private bool _isRendering;
    private bool _mayDelete;

    public RouteView(SettingsController settings, SwitchProfile route)
    {
        _settings = settings;
        Route = route;
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,38"), ColumnSpacing = 24, MinHeight = 44, Children = { _title, _apply, _edit } };
        Grid.SetColumn(_apply, 1);
        Grid.SetColumn(_edit, 2);
        _fields.Children.AddRange([
            new StackPanel { Spacing = 6, Children = { new TextBlock { Classes = { "label" }, Text = "Name" }, _name, _problem } },
            _screens, _missing, _delete]);
        Children.Add(line);
        Children.Add(_fields);

        AutomationProperties.SetName(_name, "Route name");
        _title.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        _apply.Click += (_, _) => _ = settings.Desk.ApplyAsync(Route);
        _edit.Click += (_, _) => Toggled?.Invoke(this);
        _name.LostFocus += (_, _) => SaveName();
        _name.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                SaveName();
            }
        };
        _delete.Click += (_, _) =>
        {
            if (_mayDelete)
            {
                settings.DeleteRoute(Route);
                return;
            }

            _mayDelete = true;
            _delete.Content = "Click again to delete";
        };
        _delete.LostFocus += (_, _) => AskAgain();
    }

    public event Action<RouteView>? Toggled;
    public SwitchProfile Route { get; }

    public void FocusName()
    {
        _name.Focus();
        _name.SelectAll();
    }

    public void Show(int index, bool isOpen)
    {
        var desk = _settings.Desk;
        var isPrivate = desk.Store.Current.PrivacyView;
        var title = isPrivate ? $"Saved route {index + 1}" : Route.Name;
        _title.Text = title;
        _apply.IsEnabled = !desk.IsSwitching && !desk.IsScanning && Route.Assignments.Count > 0;
        _edit.Content = isOpen ? "Done" : "Edit";
        AutomationProperties.SetName(_apply, $"Switch to {title}");
        AutomationProperties.SetName(_edit, $"{_edit.Content} {title}");
        _fields.IsVisible = isOpen;
        if (!isOpen)
        {
            AskAgain();
            return;
        }

        Shared.Hide(isPrivate, _name);
        Shared.SetText(_name, Route.Name);
        var screens = desk.Screens.Where(item => item.Choices.Count > 0).ToArray();
        _isRendering = true;
        ShowScreens(screens);
        _isRendering = false;
        var missing = Route.Assignments.Keys.Count(id => screens.All(item => item.Id != id));
        _missing.IsVisible = missing > 0;
        _missing.Text = missing == 1 ? "It also covers one screen that is not connected." : $"It also covers {missing} screens that are not connected.";
    }

    private void ShowScreens(ScreenModel[] screens)
    {
        if (!_screens.Children.Select(item => item.Tag as string).SequenceEqual(screens.Select(item => item.Id)))
        {
            _screens.Children.Clear();
            foreach (var screen in screens)
            {
                var box = new ChoiceBox();
                box.SelectionChanged += (_, _) =>
                {
                    if (!_isRendering && box.SelectedItem is Item item)
                    {
                        _settings.SetRouteInput(Route, screen.Id, item.Input);
                    }
                };
                var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
                Grid.SetColumn(box, 1);
                _screens.Children.Add(new Grid { Tag = screen.Id, ColumnDefinitions = new ColumnDefinitions("*,2*"), ColumnSpacing = 16, Children = { name, box } });
            }
        }

        foreach (var (row, screen) in _screens.Children.Cast<Grid>().Zip(screens))
        {
            ((TextBlock)row.Children[0]).Text = screen.Name;
            var box = (ComboBox)row.Children[1];
            AutomationProperties.SetName(box, screen.Name);
            byte? saved = Route.Assignments.TryGetValue(screen.Id, out var input) ? input : null;
            List<Item> items = [new(null, "Leave as it is"), .. screen.Choices.Select(item => new Item(
                item.Input, item.Computer is { } computer ? $"{computer.Name}, {item.InputName}" : item.InputName))];
            if (saved is { } value && items.All(item => item.Input != value))
            {
                items.Add(new Item(value, InputSourceCatalog.NameOf(value)));
            }

            Shared.Fill(box, items, item => item.Input == saved);
        }
    }

    private void SaveName()
    {
        // Leaving the page ends the typing too, and by then the route may be gone.
        if (_settings.Desk.Store.Current.Profiles.Contains(Route))
        {
            _problem.Text = _name.Text?.Trim() == Route.Name ? null : _settings.RenameRoute(Route, _name.Text ?? "");
        }
    }

    private void AskAgain()
    {
        _mayDelete = false;
        _delete.Content = "Delete route";
    }
}
