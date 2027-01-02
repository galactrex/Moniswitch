// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Moniswitch.Unix.Sending;

/// <summary>Holds the keyboard on a Mac. macOS lets the person decide this under Accessibility.</summary>
/// <param name="onMainThread">macOS ends a program that asks for the keyboard layout from another thread.</param>
[SupportedOSPlatform("macos")]
public sealed class MacCapture(Func<Func<IntPtr>, Task<IntPtr>> onMainThread) : ICapture
{
    private const string Services = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    private const uint LeftDown = 1, LeftUp = 2, RightDown = 3, RightUp = 4, Moved = 5, LeftDragged = 6, RightDragged = 7;
    private const uint KeyDown = 10, KeyUp = 11, FlagsChanged = 12, Scrolled = 22, OtherDown = 25, OtherUp = 26, OtherDragged = 27;
    private const uint TooSlow = 0xFFFFFFFE, TurnedOff = 0xFFFFFFFF;
    private const ulong Everything = 1 << 1 | 1 << 2 | 1 << 3 | 1 << 4 | 1 << 5 | 1 << 6 | 1 << 7 | 1 << 10 | 1 << 11 | 1 << 12
        | 1 << 22 | 1 << 25 | 1 << 26 | 1 << 27;
    private const ulong Caps = 0x10000, Shift = 0x20000;

    // Which bit says that this one modifier key is down.
    private static readonly Dictionary<int, ulong> ModifierBits = new()
    {
        [59] = 0x1, [56] = 0x2, [60] = 0x4, [55] = 0x8, [54] = 0x10, [58] = 0x20, [61] = 0x40, [62] = 0x2000
    };

    private delegate IntPtr TapCallback(IntPtr proxy, uint type, IntPtr item, IntPtr info);

    private sealed class Hold(IntPtr layout)
    {
        public IntPtr Layout { get; } = layout;
        public HashSet<int> Down { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IntPtr Tap { get; set; }
        public IntPtr Loop { get; set; }
        public double WheelX { get; set; }
        public double WheelY { get; set; }
        public bool RightOption { get; set; }
    }

    private readonly SemaphoreSlim _turn = new(1, 1);
    private Hold? _hold;

    public event Action<Captured>? Heard;
    public event Action? Lost;

    public string? FindProblem() => IsAllowed(asks: true) ? null
        : "macOS has to allow it first. Turn on Moniswitch in System Settings, Privacy & Security, Accessibility, then try again";

    public async Task HoldAsync()
    {
        await _turn.WaitAsync();
        try
        {
            if (_hold is not null)
            {
                return;
            }

            var hold = new Hold(await onMainThread(CopyLayout));
            // Before it starts, because macOS can take the keyboard back at any moment after that.
            Volatile.Write(ref _hold, hold);
            new Thread(() => Run(hold)) { IsBackground = true, Name = "Keyboard" }.Start();
            try
            {
                await hold.Started.Task;
            }
            catch
            {
                _hold = null;
                throw;
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    public async Task ReleaseAsync()
    {
        await _turn.WaitAsync();
        try
        {
            if (Interlocked.Exchange(ref _hold, null) is { } hold)
            {
                CFRunLoopStop(hold.Loop);
                await hold.Ended.Task;
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Dispose()
    {
        // macOS lets go of everything when the program ends.
    }

    internal static bool IsAllowed(bool asks)
    {
        var services = NativeLibrary.Load(Services);
        var foundation = NativeLibrary.Load(Foundation);
        IntPtr[] keys = [Marshal.ReadIntPtr(NativeLibrary.GetExport(services, "kAXTrustedCheckOptionPrompt"))];
        IntPtr[] values = [Marshal.ReadIntPtr(NativeLibrary.GetExport(foundation, asks ? "kCFBooleanTrue" : "kCFBooleanFalse"))];
        var options = CFDictionaryCreate(IntPtr.Zero, keys, values, 1,
            NativeLibrary.GetExport(foundation, "kCFTypeDictionaryKeyCallBacks"),
            NativeLibrary.GetExport(foundation, "kCFTypeDictionaryValueCallBacks"));
        try
        {
            return AXIsProcessTrustedWithOptions(options) != 0;
        }
        finally
        {
            CFRelease(options);
        }
    }

    /// <summary>A copy of the keyboard layout, or zero when it has none, as some input methods do.</summary>
    private static IntPtr CopyLayout()
    {
        var source = TISCopyCurrentKeyboardLayoutInputSource();
        if (source == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            var name = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(Carbon), "kTISPropertyUnicodeKeyLayoutData"));
            var data = TISGetInputSourceProperty(source, name);
            if (data == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            var bytes = new byte[CFDataGetLength(data)];
            Marshal.Copy(CFDataGetBytePtr(data), bytes, 0, bytes.Length);
            var copy = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, copy, bytes.Length);
            return copy;
        }
        finally
        {
            CFRelease(source);
        }
    }

    private void Run(Hold hold)
    {
        TapCallback callback = (_, type, item, _) => Filter(hold, type, item);
        // In this login session, before every other listener, and able to keep events from going on.
        hold.Tap = CGEventTapCreate(1, 0, 0, Everything, callback, IntPtr.Zero);
        if (hold.Tap == IntPtr.Zero)
        {
            Marshal.FreeHGlobal(hold.Layout);
            hold.Started.SetException(new InvalidOperationException("macOS did not hand over the keyboard. Check Accessibility in System Settings."));
            return;
        }

        var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, hold.Tap, 0);
        hold.Loop = CFRunLoopGetCurrent();
        CFRunLoopAddSource(hold.Loop, source, Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(Foundation), "kCFRunLoopCommonModes")));
        var display = CGMainDisplayID();
        // The pointer stays where it is, and its movement is still reported.
        _ = CGAssociateMouseAndMouseCursorPosition(0);
        _ = CGDisplayHideCursor(display);
        hold.Started.SetResult();
        CFRunLoopRun();

        CFMachPortInvalidate(hold.Tap);
        CFRelease(source);
        CFRelease(hold.Tap);
        _ = CGAssociateMouseAndMouseCursorPosition(1);
        _ = CGDisplayShowCursor(display);
        Marshal.FreeHGlobal(hold.Layout);
        GC.KeepAlive(callback);
        hold.Ended.SetResult();
        if (Interlocked.CompareExchange(ref _hold, null, hold) == hold)
        {
            Lost?.Invoke();
        }
    }

    // Returning the event passes it on to this Mac, and zero keeps it.
    private IntPtr Filter(Hold hold, uint type, IntPtr item)
    {
        try
        {
            switch (type)
            {
                case TooSlow or TurnedOff:
                    // Keys may have gone by unseen, so it is not safe to go on.
                    CFRunLoopStop(hold.Loop);
                    return item;
                case KeyDown or KeyUp:
                    return OnKey(hold, type == KeyUp, item) ? IntPtr.Zero : item;
                case FlagsChanged:
                    return OnModifier(hold, item) ? IntPtr.Zero : item;
                case Moved or LeftDragged or RightDragged or OtherDragged:
                    Heard?.Invoke(new CapturedMotion(CGEventGetIntegerValueField(item, 4), CGEventGetIntegerValueField(item, 5)));
                    return IntPtr.Zero;
                case LeftDown or LeftUp:
                    Heard?.Invoke(new CapturedButton(1, type == LeftDown));
                    return IntPtr.Zero;
                case RightDown or RightUp:
                    Heard?.Invoke(new CapturedButton(3, type == RightDown));
                    return IntPtr.Zero;
                case OtherDown or OtherUp:
                    // Apple counts from 0: 2 is the middle one, 3 and 4 are back and forward.
                    var button = CGEventGetIntegerValueField(item, 3) switch { 2 => 2, 3 => 4, 4 => 5, _ => 0 };
                    if (button != 0)
                    {
                        Heard?.Invoke(new CapturedButton(button, type == OtherDown));
                    }

                    return IntPtr.Zero;
                case Scrolled:
                    OnWheel(hold, item);
                    return IntPtr.Zero;
                default:
                    return item;
            }
        }
        catch (Exception)
        {
            // An exception cannot cross into macOS. Giving the keyboard back is the safe end.
            CFRunLoopStop(hold.Loop);
            return item;
        }
    }

    private bool OnKey(Hold hold, bool isUp, IntPtr item)
    {
        var key = (int)CGEventGetIntegerValueField(item, 9);
        if (isUp && !hold.Down.Remove(key))
        {
            // It went down before, and this Mac still waits for the end of it.
            return false;
        }

        var move = isUp ? KeyMove.Up : CGEventGetIntegerValueField(item, 8) != 0 ? KeyMove.Repeat : KeyMove.Down;
        if (!isUp)
        {
            hold.Down.Add(key);
        }

        var flags = CGEventGetFlags(item);
        // The left Option key is Alt on a PC, and the right one is AltGr, which types other signs.
        var state = ((flags & Shift) != 0 ? 2u : 0) | ((flags & Caps) != 0 ? 4u : 0) | (hold.RightOption ? 8u : 0);
        if (MacKeys.Translate(move, key, CharacterOf(hold.Layout, key, state), CharacterOf(hold.Layout, key, 0), (flags & Caps) != 0) is { } pressed)
        {
            Heard?.Invoke(pressed);
        }

        return true;
    }

    private bool OnModifier(Hold hold, IntPtr item)
    {
        var key = (int)CGEventGetIntegerValueField(item, 9);
        if (!ModifierBits.TryGetValue(key, out var bit))
        {
            // Caps Lock and Fn belong to this Mac. Letters already arrive as capitals.
            return false;
        }

        var isDown = (CGEventGetFlags(item) & bit) != 0;
        if (!isDown && !hold.Down.Remove(key))
        {
            return false;
        }

        if (isDown)
        {
            hold.Down.Add(key);
        }

        hold.RightOption = key == 61 ? isDown : hold.RightOption;
        Heard?.Invoke(MacKeys.Translate(isDown ? KeyMove.Down : KeyMove.Up, key, '\0', '\0', false)!);
        return true;
    }

    private void OnWheel(Hold hold, IntPtr item)
    {
        // A wheel counts whole lines, a trackpad parts of them.
        var isSmooth = CGEventGetIntegerValueField(item, 88) != 0;
        double Lines(uint whole, uint part) => isSmooth ? CGEventGetDoubleValueField(item, part) : CGEventGetIntegerValueField(item, whole);
        hold.WheelY += Lines(11, 93) * 120;
        // For Apple, left is positive.
        hold.WheelX -= Lines(12, 94) * 120;
        var (x, y) = ((int)hold.WheelX, (int)hold.WheelY);
        if (x != 0 || y != 0)
        {
            hold.WheelX -= x;
            hold.WheelY -= y;
            Heard?.Invoke(new CapturedWheel(x, y));
        }
    }

    private static char CharacterOf(IntPtr layout, int key, uint state)
    {
        if (layout == IntPtr.Zero)
        {
            return '\0';
        }

        uint dead = 0;
        var text = new ushort[4];
        // 0 is "key down". 1 gives an accent by itself instead of waiting for the next letter.
        var result = UCKeyTranslate(layout, (ushort)key, 0, state, LMGetKbdType(), 1, ref dead, 4, out var length, text);
        return result == 0 && length == 1 && text[0] >= 0x20 ? (char)text[0] : '\0';
    }

    [DllImport(Services)] private static extern byte AXIsProcessTrustedWithOptions(IntPtr options);
    [DllImport(Services)] private static extern IntPtr CGEventTapCreate(uint tap, uint place, uint options, ulong events, TapCallback callback, IntPtr info);
    [DllImport(Services)] private static extern long CGEventGetIntegerValueField(IntPtr item, uint field);
    [DllImport(Services)] private static extern double CGEventGetDoubleValueField(IntPtr item, uint field);
    [DllImport(Services)] private static extern ulong CGEventGetFlags(IntPtr item);
    [DllImport(Services)] private static extern int CGAssociateMouseAndMouseCursorPosition(uint connected);
    [DllImport(Services)] private static extern uint CGMainDisplayID();
    [DllImport(Services)] private static extern int CGDisplayHideCursor(uint display);
    [DllImport(Services)] private static extern int CGDisplayShowCursor(uint display);
    [DllImport(Foundation)] private static extern IntPtr CFDictionaryCreate(
        IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);
    [DllImport(Foundation)] private static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);
    [DllImport(Foundation)] private static extern void CFMachPortInvalidate(IntPtr port);
    [DllImport(Foundation)] private static extern IntPtr CFRunLoopGetCurrent();
    [DllImport(Foundation)] private static extern void CFRunLoopAddSource(IntPtr loop, IntPtr source, IntPtr mode);
    [DllImport(Foundation)] private static extern void CFRunLoopRun();
    [DllImport(Foundation)] private static extern void CFRunLoopStop(IntPtr loop);
    [DllImport(Foundation)] private static extern void CFRelease(IntPtr item);
    [DllImport(Foundation)] private static extern nint CFDataGetLength(IntPtr data);
    [DllImport(Foundation)] private static extern IntPtr CFDataGetBytePtr(IntPtr data);
    [DllImport(Carbon)] private static extern IntPtr TISCopyCurrentKeyboardLayoutInputSource();
    [DllImport(Carbon)] private static extern IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr name);
    [DllImport(Carbon)] private static extern byte LMGetKbdType();
    [DllImport(Carbon)] private static extern int UCKeyTranslate(IntPtr layout, ushort key, ushort action, uint modifiers, uint keyboard,
        uint options, ref uint dead, nint longest, out nint length, [Out] ushort[] text);
}
