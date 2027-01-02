using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipNote.Core;

public enum ClipKind
{
    Text,
    Html,
    Rtf,
    Image,
    FilePaths,
    Snippet,
}

public sealed class ClipItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClipKind Kind { get; set; } = ClipKind.Text;
    public string Text { get; set; } = "";
    public string Html { get; set; } = "";
    public string Rtf { get; set; } = "";
    /// <summary>PNG bytes, Base64. Empty when not an image.</summary>
    public string ImagePngBase64 { get; set; } = "";
    public List<string> FilePaths { get; set; } = new();
    public string OcrText { get; set; } = "";
    /// <summary>Display name. For snippets this is the snippet name.</summary>
    public string Title { get; set; } = "";
    public string Folder { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public bool Pinned { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public string SourceApp { get; set; } = "";
    public string SourceTitle { get; set; } = "";
    public string Hash { get; set; } = "";

    [JsonIgnore]
    public bool IsExemptFromAutoDelete =>
        Pinned || Kind == ClipKind.Snippet || !string.IsNullOrWhiteSpace(Folder);

    [JsonIgnore]
    public long PayloadBytes =>
        Encoding.UTF8.GetByteCount(Text) + Encoding.UTF8.GetByteCount(Html) +
        Encoding.UTF8.GetByteCount(Rtf) + Encoding.UTF8.GetByteCount(OcrText) +
        (ImagePngBase64.Length * 3L / 4) +
        FilePaths.Sum(p => (long)Encoding.UTF8.GetByteCount(p)) + 256;

    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title.Trim();
            var source = Kind switch
            {
                ClipKind.Image => string.IsNullOrWhiteSpace(OcrText) ? "画像" : OcrText,
                ClipKind.FilePaths => FilePaths.Count > 0 ? string.Join(", ", FilePaths.Select(Path.GetFileName)) : "ファイル",
                _ => Text,
            };
            var firstLine = source.Replace("\r", " ").Split('\n')
                .Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "(空)";
            return firstLine.Length > 80 ? firstLine[..80] + "…" : firstLine;
        }
    }

    [JsonIgnore]
    public string KindLabel => Kind switch
    {
        ClipKind.Text => "テキスト",
        ClipKind.Html => "HTML",
        ClipKind.Rtf => "書式付き",
        ClipKind.Image => "画像",
        ClipKind.FilePaths => "ファイル",
        ClipKind.Snippet => "定型文",
        _ => Kind.ToString(),
    };

    public string ComputeHash()
    {
        var sb = new StringBuilder();
        sb.Append(Kind).Append('\u001f');
        sb.Append(Text).Append('\u001f');
        sb.Append(Html).Append('\u001f');
        sb.Append(Rtf).Append('\u001f');
        sb.Append(ImagePngBase64).Append('\u001f');
        sb.Append(string.Join("\n", FilePaths));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes);
    }

    public ClipItem Clone() =>
        JsonSerializer.Deserialize<ClipItem>(JsonSerializer.Serialize(this, JsonOptions.Default), JsonOptions.Default)!;
}

/// <summary>Light/dark preference. System follows the Windows setting.</summary>
public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public sealed class AppSettings
{
    /// <summary>Empty string disables the hotkey.</summary>
    public string PopupHotkey { get; set; } = "Ctrl+Alt+V";
    /// <summary>Empty string disables the hotkey.</summary>
    public string CaptureHotkey { get; set; } = "Ctrl+Alt+S";
    /// <summary>Presentation annotation overlay (F18). Empty disables.
    /// Ctrl+Alt+P avoids PowerPoint slideshow keys (Ctrl+L/P/E/A are
    /// single-Ctrl) and PowerToys ZoomIt (Ctrl+1/2).</summary>
    public string AnnotationHotkey { get; set; } = "Ctrl+Alt+P";
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    /// <summary>Open the popup by double-tapping a modifier key.
    /// Off by default: it needs a low-level keyboard hook.</summary>
    public bool DoubleTapEnabled { get; set; }
    public DoubleTapModifier DoubleTapKey { get; set; } = DoubleTapModifier.Ctrl;
    /// <summary>0 = unlimited.</summary>
    public int RetentionDays { get; set; } = 90;
    public long CapacityBytes { get; set; } = 2L * 1024 * 1024 * 1024;
    public bool Paused { get; set; }
    public bool OcrEnabled { get; set; } = true;
    public bool AutoStart { get; set; }
    public List<string> ExcludedApps { get; set; } = new();

    public bool IsAppExcluded(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return ExcludedApps.Any(a =>
        {
            var e = a.Trim();
            if (e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) e = e[..^4];
            return string.Equals(e, name, StringComparison.OrdinalIgnoreCase);
        });
    }
}

public sealed class ClipData
{
    public List<ClipItem> Items { get; set; } = new();
    public AppSettings Settings { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions.Default);

    public static ClipData FromJson(string json) =>
        JsonSerializer.Deserialize<ClipData>(json, JsonOptions.Default) ?? new ClipData();
}

public static class JsonOptions
{
    public static readonly JsonSerializerOptions Default = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };
}
