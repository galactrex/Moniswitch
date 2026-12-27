// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using static Moniswitch.Core.Tests.Checks;

namespace Moniswitch.Core.Tests;

public static class DeskModelTests
{
    public static IReadOnlyList<Check> All =>
    [
        new("this computer first, unmatched cables last", () =>
        {
            var screen = Build(Monitor("left", 17, 1, 17, 15)).Single();
            Equal("15,17,1", string.Join(",", screen.Choices.Select(item => item.Input)));
            Equal(null, screen.Choices[2].Computer);
            Equal<byte?>(17, screen.Current?.Input);
        }),
        new("a cable the monitor forgot to list is still there", () =>
            Equal("15,17,18", string.Join(",", Build(Monitor("left", 18, 15)).Single().Choices.Select(item => item.Input)))),
        new("a monitor that does not answer is shown and not offered", () =>
            Equal(false, Build(Monitor("left", null) with { DdcAvailable = false }).Single().Answers)),
        new("private view hides model names", () =>
        {
            var store = SettingsTests.Linked();
            store.Current.PrivacyView = true;
            Equal("Display 1", DeskModel.Build([Monitor("left", 15, 15)], store.Current).Single().Name);
            Equal("left", Build(Monitor("left", 15, 15)).Single().Name);
        })
    ];

    private static IReadOnlyList<ScreenModel> Build(MonitorSnapshot monitor) =>
        DeskModel.Build([monitor], SettingsTests.Linked().Current);

    private static MonitorSnapshot Monitor(string id, byte? current, params byte[] inputs) => new(
        id, id, id, id, id, 1, new Rectangle(0, 0, 1920, 1080),
        [.. inputs.Select(input => new InputSource(input, $"Input {input}"))], current, true);
}
