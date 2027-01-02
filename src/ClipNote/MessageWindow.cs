using System;
using System.Windows;
using System.Windows.Interop;
using ClipNote.Core;

namespace ClipNote.App;

/// <summary>Hidden message-only window receiving WM_CLIPBOARDUPDATE and WM_HOTKEY.</summary>
internal sealed class MessageWindow : IDisposable
{
    public const int HotkeyPopupId = 1;
    public const int HotkeyCaptureId = 2;
    public const int HotkeyAnnotationId = 3;

    private readonly HwndSource _source;
    public IntPtr Handle => _source.Handle;

    public event Action? ClipboardUpdated;
    public event Action<int>? HotkeyPressed;

    public MessageWindow()
    {
        var parameters = new HwndSourceParameters("ClipNoteMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        NativeMethods.AddClipboardFormatListener(Handle);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            ClipboardUpdated?.Invoke();
        }
        else if (msg == NativeMethods.WM_HOTKEY)
        {
            HotkeyPressed?.Invoke(wParam.ToInt32());
            handled = true;
        }
        return IntPtr.Zero;
    }

    /// <summary>Registers all hotkeys. Returns an error message per failed
    /// hotkey, or null entries on success.</summary>
    public (string? PopupError, string? CaptureError, string? AnnotationError)
        RegisterHotkeys(AppSettings settings)
    {
        NativeMethods.UnregisterHotKey(Handle, HotkeyPopupId);
        NativeMethods.UnregisterHotKey(Handle, HotkeyCaptureId);
        NativeMethods.UnregisterHotKey(Handle, HotkeyAnnotationId);
        return (
            Register(HotkeyPopupId, settings.PopupHotkey, "呼び出しキー"),
            Register(HotkeyCaptureId, settings.CaptureHotkey, "キャプチャキー"),
            Register(HotkeyAnnotationId, settings.AnnotationHotkey, "注釈キー"));
    }

    private string? Register(int id, string text, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return null; // disabled
        if (!HotkeySpec.TryParse(text, out var spec))
            return $"{label}「{text}」を解釈できません。設定で選び直してください。";
        return NativeMethods.RegisterHotKey(Handle, id, spec.Modifiers, spec.VirtualKey)
            ? null
            : $"{label}「{text}」は他のアプリと競合しているため登録できませんでした。" +
              "設定で別のキーに変更してください。";
    }

    public void Dispose()
    {
        NativeMethods.UnregisterHotKey(Handle, HotkeyPopupId);
        NativeMethods.UnregisterHotKey(Handle, HotkeyCaptureId);
        NativeMethods.UnregisterHotKey(Handle, HotkeyAnnotationId);
        NativeMethods.RemoveClipboardFormatListener(Handle);
        _source.Dispose();
    }
}
