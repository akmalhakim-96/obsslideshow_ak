using System.Diagnostics;
using System.Runtime.InteropServices;
using SlideBridge.Core;

namespace SlideBridge;

/// <summary>
/// System-wide low-level keyboard hook for USB presenter clickers (Page Down / Page Up).
/// While the slideshow runs, those keys drive the slideshow whatever window has focus (OBS, browser…)
/// and are swallowed so they don't also scroll the focused app. When the slideshow is stopped,
/// or the option is off, every key passes through untouched.
/// Must be installed on a thread with a message loop (the WinForms UI thread).
/// </summary>
sealed class ClickerHook : IDisposable
{
    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    const uint LLKHF_INJECTED = 0x10;

    readonly SlideHub _hub;
    readonly LowLevelKeyboardProc _proc; // keep a reference so the GC doesn't collect the delegate
    IntPtr _hook;

    public bool Enabled { get; set; } = true;

    public ClickerHook(SlideHub hub)
    {
        _hub = hub;
        _proc = HookProc;
        using var module = Process.GetCurrentProcess().MainModule;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module?.ModuleName), 0);
        if (_hook == IntPtr.Zero) Log.Write($"clicker hook failed: {Marshal.GetLastWin32Error()}");
        else Log.Write("clicker hook installed (Page Down / Page Up)");
    }

    IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            bool injected = (info.flags & LLKHF_INJECTED) != 0;
            if (!injected && RemoteKeys.ShouldHandle((int)info.vkCode, Enabled, _hub.Current))
            {
                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    var kind = RemoteKeys.Map((int)info.vkCode)!.Value;
                    // Never block inside the hook: Windows drops hooks that take too long.
                    _ = Task.Run(() => _hub.Handle(new Command(kind)));
                }
                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN or WM_KEYUP or WM_SYSKEYUP) return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
    }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
