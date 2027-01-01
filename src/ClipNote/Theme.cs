using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ClipNote.App;

/// <summary>Minimal Windows 11 Fluent-ish palette following the system
/// light/dark setting. Code-only styles (no XAML).</summary>
internal sealed class Theme
{
    public bool IsDark { get; private init; }
    public Brush Background { get; private init; } = Brushes.White;
    public Brush Surface { get; private init; } = Brushes.White;
    public Brush SurfaceAlt { get; private init; } = Brushes.WhiteSmoke;
    public Brush Text { get; private init; } = Brushes.Black;
    public Brush Muted { get; private init; } = Brushes.Gray;
    public Brush Border { get; private init; } = Brushes.LightGray;
    public Brush Accent { get; private init; } = Brushes.DodgerBlue;
    public Brush AccentText { get; private init; } = Brushes.White;
    public Brush Selection { get; private init; } = Brushes.LightBlue;

    public static readonly FontFamily UiFont =
        new("Yu Gothic UI, Segoe UI, Meiryo UI, sans-serif");

    public static Theme Current()
    {
        var dark = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            dark = key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            // fall back to light
        }
        return dark ? Dark() : Light();
    }

    private static Brush B(string hex) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private static Theme Light() => new()
    {
        IsDark = false,
        Background = B("#F3F3F3"), Surface = B("#FFFFFF"), SurfaceAlt = B("#F9F9F9"),
        Text = B("#1A1A1A"), Muted = B("#616161"), Border = B("#E0E0E0"),
        Accent = B("#0067C0"), AccentText = B("#FFFFFF"), Selection = B("#CCE4F7"),
    };

    private static Theme Dark() => new()
    {
        IsDark = true,
        Background = B("#202020"), Surface = B("#2C2C2C"), SurfaceAlt = B("#272727"),
        Text = B("#FFFFFF"), Muted = B("#A6A6A6"), Border = B("#3D3D3D"),
        Accent = B("#4CC2FF"), AccentText = B("#000000"), Selection = B("#2D4A63"),
    };

    public void ApplyTo(Window window)
    {
        window.Background = Background;
        window.Foreground = Text;
        window.FontFamily = UiFont;
        window.FontSize = 13;
    }

    public Button MakeButton(string content, bool primary = false)
    {
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 8, 0),
            Background = primary ? Accent : Surface,
            Foreground = primary ? AccentText : Text,
            BorderBrush = Border,
            BorderThickness = new Thickness(1),
            FontFamily = UiFont,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        return button;
    }

    public TextBox MakeTextBox(bool multiline = false)
    {
        var box = new TextBox
        {
            Background = Surface,
            Foreground = Text,
            BorderBrush = Border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4, 6, 4),
            FontFamily = UiFont,
            CaretBrush = Text,
        };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        return box;
    }

    public TextBlock MakeLabel(string text, bool muted = false, double size = 12)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = muted ? Muted : Text,
            FontFamily = UiFont,
            FontSize = size,
            Margin = new Thickness(0, 6, 0, 2),
            TextWrapping = TextWrapping.Wrap,
        };
    }

    public ListBox MakeListBox()
    {
        return new ListBox
        {
            Background = Surface,
            Foreground = Text,
            BorderBrush = Border,
            BorderThickness = new Thickness(1),
            FontFamily = UiFont,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
    }
}
