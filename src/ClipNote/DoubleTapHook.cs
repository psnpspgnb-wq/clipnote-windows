using System;
using System.Runtime.InteropServices;
using System.Windows;
using ClipNote.Core;

namespace ClipNote.App;

/// <summary>
/// Low-level keyboard hook (WH_KEYBOARD_LL) feeding a
/// <see cref="DoubleTapDetector"/>. Only installed while the double-tap
/// setting is enabled: global hooks can be flagged by EDR/antivirus, so
/// this stays opt-in. Keystrokes are never swallowed or recorded beyond
/// the detector's timing state.
/// </summary>
internal sealed class DoubleTapHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint LlkHfInjected = 0x10;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook, LowLevelKeyboardProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hook;
    private DoubleTapDetector? _detector;

    public event Action? Triggered;

    /// <summary>When true, events are ignored (e.g. while recording a
    /// hotkey in the settings window).</summary>
    public Func<bool>? Suppressed { get; set; }

    public DoubleTapHook()
    {
        // Keep the delegate alive for the hook's lifetime.
        _proc = HookCallback;
    }

    public bool IsRunning => _hook != IntPtr.Zero;

    /// <summary>Starts (or restarts with a new key) the hook.
    /// Returns false when Windows refuses the hook.</summary>
    public bool Start(DoubleTapModifier modifier)
    {
        Stop();
        _detector = new DoubleTapDetector(modifier);
        _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }

    public void Stop()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        _detector?.Reset();
        _detector = null;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && _detector is { } detector &&
                Suppressed?.Invoke() != true)
            {
                var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                // Ignore synthetic input (including our own Ctrl+V paste).
                if ((data.Flags & LlkHfInjected) == 0)
                {
                    var message = wParam.ToInt32();
                    var triggered = message switch
                    {
                        WmKeyDown or WmSysKeyDown =>
                            detector.OnKeyDown((int)data.VkCode, data.Time),
                        WmKeyUp or WmSysKeyUp =>
                            detector.OnKeyUp((int)data.VkCode, data.Time),
                        _ => false,
                    };
                    if (triggered)
                    {
                        // Leave the hook callback before opening windows.
                        Application.Current?.Dispatcher.BeginInvoke(
                            () => Triggered?.Invoke());
                    }
                }
            }
        }
        catch
        {
            // A hook callback must never throw into the message loop.
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();
}
