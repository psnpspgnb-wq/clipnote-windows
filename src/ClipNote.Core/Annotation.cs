namespace ClipNote.Core;

/// <summary>
/// Presentation annotation tools (REQUIREMENTS F18). References: Microsoft
/// ZoomIt (hotkey, color keys R/G/B/Y/O/P, Shift+color = highlight,
/// Ctrl+Z undo, E clear, Esc/right-click exit), gInk / ppInk (minimal UI
/// during presentation, pointer vs drawing mode separation, spotlight).
/// Annotations are temporary only: never saved, never touch the clipboard.
/// </summary>
public enum AnnotationTool
{
    Laser,
    Pen,
    Highlighter,
    Rectangle,
    Ellipse,
    Arrow,
    Spotlight,
}

public sealed record AnnotationColor(string Name, uint Argb, char Key);

public readonly record struct DimRect(double X, double Y, double Width, double Height);

public static class AnnotationPalette
{
    /// <summary>ZoomIt-style color keys. Alpha is applied by the renderer
    /// (pen = opaque, highlighter = translucent).</summary>
    public static IReadOnlyList<AnnotationColor> Colors { get; } = new[]
    {
        new AnnotationColor("赤", 0xFFFF3B30, 'R'),
        new AnnotationColor("黄", 0xFFFFCC00, 'Y'),
        new AnnotationColor("緑", 0xFF34C759, 'G'),
        new AnnotationColor("青", 0xFF0A84FF, 'B'),
        new AnnotationColor("橙", 0xFFFF9500, 'O'),
        new AnnotationColor("桃", 0xFFFF2D92, 'P'),
    };

    /// <summary>Pen widths in DIP. The highlighter multiplies by
    /// <see cref="HighlighterWidthFactor"/>.</summary>
    public static IReadOnlyList<double> Widths { get; } = new[] { 2.0, 4.0, 8.0 };

    public const double HighlighterWidthFactor = 4.0;
    public const byte HighlighterAlpha = 0x66;
    public const int MaxStrokes = 200;
    public const int MaxPointsPerStroke = 5000;
    public const double SpotlightRadius = 160.0;
}

/// <summary>Pure tool state for the annotation overlay. The WPF window owns
/// rendering and input; this class owns selection rules so they are
/// testable without Windows.</summary>
public sealed class AnnotationState
{
    public AnnotationTool Tool { get; private set; } = AnnotationTool.Laser;
    public int ColorIndex { get; private set; }
    public int WidthIndex { get; private set; } = 1;
    public int StrokeCount { get; private set; }

    public AnnotationColor Color => AnnotationPalette.Colors[ColorIndex];
    public double Width => AnnotationPalette.Widths[WidthIndex];

    /// <summary>Laser and spotlight must let clicks reach the app behind
    /// (e.g. PowerPoint slide advance), so the overlay is click-through
    /// in these modes (gInk pointer/drawing separation).</summary>
    public bool IsClickThrough =>
        Tool is AnnotationTool.Laser or AnnotationTool.Spotlight;

    public bool IsDrawing => !IsClickThrough;

    public void SelectTool(AnnotationTool tool) => Tool = tool;

    /// <summary>Digit keys 1-7 select tools in enum order.</summary>
    public bool SelectToolByDigit(int digit)
    {
        if (digit < 1 || digit > 7) return false;
        Tool = (AnnotationTool)(digit - 1);
        return true;
    }

    /// <summary>ZoomIt color keys. With Shift held the color also switches
    /// to the highlighter (ZoomIt: Shift+color = highlight).</summary>
    public bool SelectColorByKey(char key, bool shift)
    {
        var upper = char.ToUpperInvariant(key);
        for (var i = 0; i < AnnotationPalette.Colors.Count; i++)
        {
            if (AnnotationPalette.Colors[i].Key != upper) continue;
            ColorIndex = i;
            if (shift && Tool != AnnotationTool.Highlighter)
                Tool = AnnotationTool.Highlighter;
            return true;
        }
        return false;
    }

    public void SelectColor(int index)
    {
        if (index >= 0 && index < AnnotationPalette.Colors.Count)
            ColorIndex = index;
    }

    public void CycleWidth(int delta)
    {
        var count = AnnotationPalette.Widths.Count;
        WidthIndex = ((WidthIndex + delta) % count + count) % count;
    }

    /// <summary>Registers a finished stroke. Returns true when the oldest
    /// stroke must be dropped to stay within the cap.</summary>
    public bool AddStroke()
    {
        StrokeCount++;
        if (StrokeCount <= AnnotationPalette.MaxStrokes) return false;
        StrokeCount = AnnotationPalette.MaxStrokes;
        return true;
    }

    public bool UndoStroke()
    {
        if (StrokeCount == 0) return false;
        StrokeCount--;
        return true;
    }

    public void ClearStrokes() => StrokeCount = 0;

    /// <summary>Effective stroke width for the current tool.</summary>
    public double EffectiveWidth => Tool == AnnotationTool.Highlighter
        ? Width * AnnotationPalette.HighlighterWidthFactor
        : Width;

    /// <summary>Effective alpha for the current tool.</summary>
    public byte EffectiveAlpha => Tool == AnnotationTool.Highlighter
        ? AnnotationPalette.HighlighterAlpha
        : (byte)0xFF;
}

public static class AnnotationGeometry
{
    /// <summary>
    /// The four rectangles that dim everything outside the spotlight
    /// square around (centerX, centerY). The circle itself is drawn by
    /// the renderer; corners of the square stay dim via a circular mask
    /// there. Coordinates are clamped to the bounds; empty rects are
    /// omitted.
    /// </summary>
    public static IReadOnlyList<DimRect> SpotlightDimRects(
        double boundsWidth, double boundsHeight,
        double centerX, double centerY, double radius)
    {
        var r = Math.Max(0, radius);
        var left = Math.Clamp(centerX - r, 0, boundsWidth);
        var right = Math.Clamp(centerX + r, 0, boundsWidth);
        var top = Math.Clamp(centerY - r, 0, boundsHeight);
        var bottom = Math.Clamp(centerY + r, 0, boundsHeight);
        var rects = new List<DimRect>(4);
        void Add(double x, double y, double w, double h)
        {
            if (w > 0 && h > 0) rects.Add(new DimRect(x, y, w, h));
        }
        Add(0, 0, boundsWidth, top);                       // above
        Add(0, bottom, boundsWidth, boundsHeight - bottom); // below
        Add(0, top, left, bottom - top);                    // left
        Add(right, top, boundsWidth - right, bottom - top); // right
        return rects;
    }

    /// <summary>Arrow head wing points for a line from (x1,y1) to (x2,y2).
    /// Head length scales with stroke width, clamped to the line length.</summary>
    public static (double X1, double Y1, double X2, double Y2) ArrowHead(
        double x1, double y1, double x2, double y2, double width)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.001) return (x2, y2, x2, y2);
        var head = Math.Min(length, Math.Max(14, width * 4));
        var ux = dx / length;
        var uy = dy / length;
        const double cos = 0.8660254; // cos(30°)
        const double sin = 0.5;       // sin(30°)
        // Rotate the reverse direction by ±30°.
        var ax = x2 - head * (ux * cos - uy * sin);
        var ay = y2 - head * (uy * cos + ux * sin);
        var bx = x2 - head * (ux * cos + uy * sin);
        var by = y2 - head * (uy * cos - ux * sin);
        return (ax, ay, bx, by);
    }

    /// <summary>True when the new point is far enough from the last kept
    /// point to be worth storing (keeps stroke memory bounded).</summary>
    public static bool ShouldKeepPoint(
        double lastX, double lastY, double x, double y, double minDistance = 2.0)
    {
        var dx = x - lastX;
        var dy = y - lastY;
        return dx * dx + dy * dy >= minDistance * minDistance;
    }
}

public static class MemoryFormat
{
    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024.0:F1} MB";
        return $"{bytes / 1024.0 / 1024.0 / 1024.0:F2} GB";
    }
}
