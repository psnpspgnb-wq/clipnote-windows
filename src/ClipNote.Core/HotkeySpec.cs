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
        "Ctrl+Alt+Space", "Win+Alt+V", "Win+Alt+S",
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
            _ => 0,
        };
        if (vk != 0) return true;
        if (part.Length >= 2 && (part[0] == 'F' || part[0] == 'f') &&
            int.TryParse(part[1..], out var n) && n is >= 1 and <= 24)
        {
            vk = (uint)(0x70 + n - 1);
            return true;
        }
        return false;
    }
}
