namespace ClipNote.Core;

/// <summary>A parsed global-hotkey combination such as "Ctrl+Alt+V".
/// Modifier values match Win32 RegisterHotKey fsModifiers.</summary>
public sealed record HotkeySpec(uint Modifiers, uint VirtualKey, string Display)
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    public static IReadOnlyList<string> Presets { get; } = new[]
    {
        "Ctrl+Alt+V", "Ctrl+Alt+S", "Ctrl+Alt+C", "Ctrl+Alt+X",
        "Ctrl+Shift+V", "Ctrl+Shift+S", "Alt+V", "Alt+S",
        "Ctrl+Alt+Space", "Ctrl+Alt+P", "Win+Alt+V", "Win+Alt+S",
    };

    public static bool TryParse(string? text, out HotkeySpec spec)
    {
        spec = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint modifiers = ModNoRepeat;
        uint vk = 0;
        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= ModControl; break;
                case "alt": modifiers |= ModAlt; break;
                case "shift": modifiers |= ModShift; break;
                case "win": case "windows": modifiers |= ModWin; break;
                default:
                    if (!TryKey(part, out vk)) return false;
                    break;
            }
        }
        if (vk == 0) return false;
        // Require at least one real modifier so plain typing keys are never grabbed.
        if ((modifiers & (ModAlt | ModControl | ModShift | ModWin)) == 0) return false;
        spec = new HotkeySpec(modifiers, vk, text.Trim());
        return true;
    }

    /// <summary>Builds a canonical hotkey string (e.g. "Ctrl+Alt+V") from a
    /// recorded key press, PowerToys "record shortcut" style. Returns null
    /// when the combination is not usable as a global hotkey: no modifier,
    /// a modifier key itself, or an unsupported key.</summary>
    public static string? FromKeys(
        bool ctrl, bool alt, bool shift, bool win, uint virtualKey)
    {
        if (!ctrl && !alt && !shift && !win) return null;
        if (KeyName(virtualKey) is not { } key) return null;
        var parts = new List<string>();
        if (win) parts.Add("Win");
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(key);
        return string.Join("+", parts);
    }

    /// <summary>Canonical display name for a virtual-key code, or null when
    /// the key cannot be part of a recorded hotkey (modifiers, Esc, IME and
    /// other special keys).</summary>
    public static string? KeyName(uint vk)
    {
        if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9'))
            return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x70 + 1); // F1-F24
        if (vk is >= 0x60 and <= 0x69) return "Num" + (vk - 0x60);   // numpad
        return vk switch
        {
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0x2D => "Insert",
            0x2E => "Delete",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x6A => "NumMultiply",
            0x6B => "NumAdd",
            0x6D => "NumSubtract",
            0x6E => "NumDecimal",
            0x6F => "NumDivide",
            0xBA => "Semicolon",
            0xBB => "Equal",
            0xBC => "Comma",
            0xBD => "Minus",
            0xBE => "Period",
            0xBF => "Slash",
            0xC0 => "BackQuote",
            0xDB => "BracketLeft",
            0xDC => "Backslash",
            0xDD => "BracketRight",
            0xDE => "Quote",
            _ => null,
        };
    }

    private static bool TryKey(string part, out uint vk)
    {
        vk = 0;
        if (part.Length == 1)
        {
            var c = char.ToUpperInvariant(part[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
            {
                vk = c;
                return true;
            }
            return false;
        }
        vk = part.ToLowerInvariant() switch
        {
            "space" => 0x20,
            "tab" => 0x09,
            "enter" or "return" => 0x0D,
            "esc" or "escape" => 0x1B,
            "insert" or "ins" => 0x2D,
            "delete" or "del" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "left" => 0x25,
            "up" => 0x26,
            "right" => 0x27,
            "down" => 0x28,
            "nummultiply" => 0x6A,
            "numadd" => 0x6B,
            "numsubtract" => 0x6D,
            "numdecimal" => 0x6E,
            "numdivide" => 0x6F,
            "semicolon" => 0xBA,
            "equal" => 0xBB,
            "comma" => 0xBC,
            "minus" => 0xBD,
            "period" => 0xBE,
            "slash" => 0xBF,
            "backquote" => 0xC0,
            "bracketleft" => 0xDB,
            "backslash" => 0xDC,
            "bracketright" => 0xDD,
            "quote" => 0xDE,
            _ => 0,
        };
        if (vk != 0) return true;
        if (part.Length == 4 && part.StartsWith("Num", StringComparison.OrdinalIgnoreCase) &&
            part[3] is >= '0' and <= '9')
        {
            vk = (uint)(0x60 + (part[3] - '0'));
            return true;
        }
        if (part.Length >= 2 && (part[0] == 'F' || part[0] == 'f') &&
            int.TryParse(part[1..], out var n) && n is >= 1 and <= 24)
        {
            vk = (uint)(0x70 + n - 1);
            return true;
        }
        return false;
    }
}
