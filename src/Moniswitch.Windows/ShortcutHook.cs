// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Moniswitch.Core;

namespace Moniswitch.Windows;

/// <summary>
/// Watches for the shortcut with a low-level keyboard hook. The hook has a
/// thread of its own, because Windows drops hooks whose thread is slow and the
/// interface thread sometimes is. It never blocks or stores a key.
/// </summary>
public sealed class ShortcutHook : IShortcutGuard, IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint WmApp = 0x8000;
    private const uint WmQuit = 0x0012;
    private const uint LlkhfInjected = 0x00000010;
    private readonly LowLevelKeyboardProc _keyboardProc;
    private readonly Func<bool> _inputIsRemote;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly Thread _thread;
    private readonly Timer _refresh;
    private ShortcutTracker _tracker;
    private uint _threadId;
    private volatile bool _registered;
    private IntPtr _hook;

    public ShortcutHook(HotkeyBinding binding, Func<bool> inputIsRemote)
    {
        _tracker = new ShortcutTracker(binding);
        _inputIsRemote = inputIsRemote;
        _keyboardProc = OnKey;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Moniswitch shortcut" };
        _thread.Start();
        ready.Wait();
        // Deskflow installs hooks of its own at any time; stay in front of it.
        // Tracked keys survive this, so a held shortcut is not forgotten.
        _refresh = new Timer(_ => Post(Install), null, 1000, 1000);
    }

    /// <summary>Raised on a pool thread after every key of the shortcut is up again.</summary>
    public event Action? Pressed;

    public bool IsRegistered => _registered;

    public void SetBinding(HotkeyBinding binding) => Invoke(() => _tracker = new ShortcutTracker(binding));

    public void EnsureFirstInHookChain() => Invoke(Install);

    public async Task WaitForShortcutReleaseAsync()
    {
        var deadline = Environment.TickCount64 + 3000;
        while (true)
        {
            var anyDown = false;
            Invoke(() =>
            {
                _tracker.ReleaseStaleKeys(KeyStateReader);
                anyDown = _tracker.AnyDown;
            });
            if (!anyDown)
            {
                return;
            }

            if (Environment.TickCount64 >= deadline)
            {
                throw new InvalidOperationException("Let go of the shortcut keys, then try again.");
            }

            await Task.Delay(20);
        }
    }

    // Deskflow consumes keys while they belong to the other computer, so
    // Windows reports them as released even while they are held.
    private Func<Keys, bool>? KeyStateReader => _inputIsRemote() ? null : key => GetAsyncKeyState((int)key) < 0;

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        // Creates the message queue before anyone posts to it.
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        Install();
        ready.Set();
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
        {
            while (_work.TryDequeue(out var action))
            {
                action();
            }
        }

        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        _registered = false;
    }

    private void Install()
    {
        var replacement = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, GetModuleHandle(null), 0);
        if (replacement == IntPtr.Zero)
        {
            return;
        }

        var previous = _hook;
        _hook = replacement;
        _registered = true;
        if (previous != IntPtr.Zero)
        {
            UnhookWindowsHookEx(previous);
        }
    }

    private void Post(Action action)
    {
        _work.Enqueue(action);
        PostThreadMessage(_threadId, WmApp, IntPtr.Zero, IntPtr.Zero);
    }

    private void Invoke(Action action)
    {
        using var done = new ManualResetEventSlim();
        Post(() =>
        {
            action();
            // The caller may have stopped waiting while Moniswitch closes.
            try { done.Set(); } catch (ObjectDisposedException) { }
        });
        done.Wait(1000);
    }

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<KeyboardHookData>(data);
            var kind = message.ToInt32();
            var isDown = kind is WmKeyDown or WmSysKeyDown;
            if ((key.Flags & LlkhfInjected) == 0 && (isDown || kind is WmKeyUp or WmSysKeyUp) &&
                _tracker.Observe((Keys)key.VirtualKey, isDown, Environment.TickCount64, KeyStateReader))
            {
                // Leave the hook before anything is sent to Deskflow. By then
                // Deskflow has seen every shortcut key go up.
                ThreadPool.QueueUserWorkItem(_ => Pressed?.Invoke());
            }
        }

        // Deskflow must see the same key press, so this never consumes one.
        return CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose()
    {
        _refresh.Dispose();
        PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
    }

    private delegate IntPtr LowLevelKeyboardProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookData
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int kind, LowLevelKeyboardProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Message message, IntPtr window, uint first, uint last);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out Message message, IntPtr window, uint first, uint last, uint remove);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
