// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Moniswitch.Core;

namespace Moniswitch.App;

/// <summary>The monitors in the arrangement they have on the desk.</summary>
public sealed class DeskView : Panel
{
    private const double Gap = 18;

    public event Action<string, byte>? SwitchRequested;
    public event Action<string, byte, string?>? MatchRequested;
    public event Action<string>? MainRequested;

    public IReadOnlyList<ScreenView> Screens => [.. Children.OfType<ScreenView>()];

    /// <summary>Updates screens in place, so the keyboard focus stays where the person left it.</summary>
    public void Show(IReadOnlyList<ScreenModel> models, AppSettings settings, Pictures pictures, bool canSwitch)
    {
        // Tab follows the desk from left to right, then down.
        var ordered = models.OrderBy(item => item.Bounds.Left).ThenBy(item => item.Bounds.Top).ToArray();
        if (!Screens.Select(item => item.Model.Id).SequenceEqual(ordered.Select(item => item.Id)))
        {
            Children.Clear();
            foreach (var model in ordered)
            {
                var screen = new ScreenView(model);
                screen.SwitchRequested += input => SwitchRequested?.Invoke(model.Id, input);
                screen.MatchRequested += (input, computer) => MatchRequested?.Invoke(model.Id, input, computer);
                screen.MainRequested += () => MainRequested?.Invoke(model.Id);
                Children.Add(screen);
            }
        }

        foreach (var (screen, model) in Screens.Zip(ordered))
        {
            screen.Show(model, settings, pictures, canSwitch);
        }

        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size available)
    {
        var places = Places(available);
        foreach (var (child, place) in Children.Zip(places))
        {
            child.Measure(place.Size);
        }

        return new Size(
            double.IsInfinity(available.Width) ? 0 : available.Width,
            double.IsInfinity(available.Height) ? 0 : available.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (child, place) in Children.Zip(Places(final)))
        {
            child.Arrange(place);
        }

        return final;
    }

    private Rect[] Places(Size size) =>
        double.IsInfinity(size.Width) || double.IsInfinity(size.Height)
            ? [.. Children.Select(_ => new Rect(0, 0, 320, 180))]
            : [.. DeskLayout
                .Arrange([.. Screens.Select(item => item.Model.Bounds)], size.Width, size.Height, Gap, ScreenView.CaptionHeight)
                .Select(item => new Rect(item.X, item.Y, item.Width, item.Height + ScreenView.CaptionHeight))];
}
