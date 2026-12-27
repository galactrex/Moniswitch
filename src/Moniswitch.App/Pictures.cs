// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia.Media;
using Avalonia.Media.Imaging;
using Moniswitch.Core;

namespace Moniswitch.App;

/// <summary>What fills a screen: this computer's wallpaper, or a plain colour for one we cannot see yet.</summary>
public sealed class Pictures
{
    private static readonly IBrush OtherComputer = new SolidColorBrush(Color.Parse("#29656B"));
    private static readonly IBrush NoComputer = new SolidColorBrush(Color.Parse("#313844"));
    private static readonly IBrush ThisComputer = new SolidColorBrush(Color.Parse("#35518C"));
    private readonly Func<string?> _findWallpaper;
    private Bitmap? _wallpaper;
    private (string Path, DateTime Changed)? _loaded;

    public Pictures(Func<string?> findWallpaper) => _findWallpaper = findWallpaper;

    /// <returns>True when the picture is a different one now.</returns>
    public async Task<bool> LoadAsync()
    {
        try
        {
            var found = await Task.Run(() =>
                _findWallpaper() is { } path ? (path, File.GetLastWriteTimeUtc(path)) : ((string, DateTime)?)null);
            if (found == _loaded)
            {
                return false;
            }

            // The previous picture is left to the garbage collector: a frame
            // that still shows it may be on its way to the screen.
            _wallpaper = found is { } file
                ? await Task.Run(() =>
                {
                    using var stream = File.OpenRead(file.Item1);
                    return Bitmap.DecodeToWidth(stream, 1600);
                })
                : null;
            _loaded = found;
            return true;
        }
        catch (Exception)
        {
            // Any file can be set as a wallpaper, including one this cannot
            // decode. The plain colour says the same thing.
            return false;
        }
    }

    public bool HasPicture(Computer? computer) => computer is { IsThis: true } && _wallpaper is not null;

    public IBrush For(Computer? computer) => computer switch
    {
        null => NoComputer,
        { IsThis: false } => OtherComputer,
        _ => _wallpaper is { } picture ? new ImageBrush(picture) { Stretch = Stretch.UniformToFill } : ThisComputer
    };
}
