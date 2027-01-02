namespace ClipNote.Core;

/// <summary>RGB color helpers for following the Windows accent color.
/// Pure logic (no OS calls) so the byte-order conversions are testable.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>DwmGetColorizationColor returns 0xAARRGGBB.</summary>
    public static Rgb FromArgbDword(uint value) => new(
        (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    /// <summary>HKCU\Software\Microsoft\Windows\DWM "AccentColor" is stored
    /// as 0xAABBGGRR (ABGR).</summary>
    public static Rgb FromAbgrDword(uint value) => new(
        (byte)value, (byte)(value >> 8), (byte)(value >> 16));

    /// <summary>Perceived luminance, 0 (black) to 255 (white).</summary>
    public double Luminance => 0.299 * R + 0.587 * G + 0.114 * B;

    /// <summary>True when black text reads better on this color than white.</summary>
    public bool PreferBlackText => Luminance > 160;

    /// <summary>Blends toward <paramref name="other"/>; amount 0 keeps this
    /// color, 1 returns the other color.</summary>
    public Rgb Blend(Rgb other, double amount)
    {
        var t = Math.Clamp(amount, 0, 1);
        return new Rgb(
            (byte)Math.Round(R + (other.R - R) * t),
            (byte)Math.Round(G + (other.G - G) * t),
            (byte)Math.Round(B + (other.B - B) * t));
    }

    /// <summary>Adjusts an accent color so it stays readable as a button /
    /// selection color on a light or dark background: very dark accents are
    /// lightened in dark mode, very light accents darkened in light mode.</summary>
    public Rgb AdjustedForBackground(bool darkBackground)
    {
        if (darkBackground && Luminance < 90)
            return Blend(new Rgb(255, 255, 255), 0.45);
        if (!darkBackground && Luminance > 210)
            return Blend(new Rgb(0, 0, 0), 0.35);
        return this;
    }
}
