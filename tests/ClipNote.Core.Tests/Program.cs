using System.Text;
using ClipNote.Core;

var failures = 0;
var checks = 0;

void Check(bool condition, string name)
{
    checks++;
    if (condition)
    {
        Console.WriteLine($"PASS {name}");
    }
    else
    {
        failures++;
        Console.WriteLine($"FAIL {name}");
    }
}

void Eq<T>(T expected, T actual, string name) =>
    Check(EqualityComparer<T>.Default.Equals(expected, actual),
        $"{name} (expected={expected}, actual={actual})");

var now = new DateTimeOffset(2027, 1, 1, 12, 34, 56, TimeSpan.FromHours(9));

// --- dedupe ---
var items = new List<ClipItem>();
var a = ClipStore.AddOrTouch(items, new ClipItem { Text = "hello", SourceApp = "notepad" }, now);
var b = ClipStore.AddOrTouch(items, new ClipItem { Text = "hello", SourceApp = "code" },
    now.AddMinutes(5));
Eq(1, items.Count, "dedupe keeps one item");
Check(ReferenceEquals(a, b), "dedupe returns existing item");
Eq("code", a.SourceApp, "dedupe updates source app");
Eq(now.AddMinutes(5), a.UpdatedAt, "dedupe touches UpdatedAt");
ClipStore.AddOrTouch(items, new ClipItem { Text = "world" }, now);
Eq(2, items.Count, "different text adds item");
var snip1 = ClipStore.AddOrTouch(items,
    new ClipItem { Kind = ClipKind.Snippet, Title = "挨拶", Text = "hello" }, now);
var snip2 = ClipStore.AddOrTouch(items,
    new ClipItem { Kind = ClipKind.Snippet, Title = "挨拶2", Text = "hello" }, now);
Check(!ReferenceEquals(snip1, snip2), "snippets are not deduped");

// --- search ---
var pool = new List<ClipItem>
{
    new() { Text = "請求書 2027年1月分", Folder = "経理", Tags = { "月次" }, UpdatedAt = now },
    new() { Text = "会議メモ", OcrText = "請求金額 10000円", UpdatedAt = now.AddHours(-1) },
    new() { Kind = ClipKind.Snippet, Title = "署名", Text = "よろしくお願いします", UpdatedAt = now.AddHours(-2) },
    new() { Kind = ClipKind.Image, OcrText = "領収書 合計", Pinned = true, UpdatedAt = now.AddDays(-3) },
};
Eq(2, ClipStore.Search(pool, new SearchFilter("請求")).Count, "search hits text and OCR");
Eq(1, ClipStore.Search(pool, new SearchFilter("請求 月次")).Count, "multi-word AND search");
Eq(1, ClipStore.Search(pool, new SearchFilter("請求　月次")).Count, "fullwidth space AND search");
Eq(1, ClipStore.Search(pool, new SearchFilter("", Folder: "経理")).Count, "folder filter");
Eq(1, ClipStore.Search(pool, new SearchFilter("", PinnedOnly: true)).Count, "pinned filter");
Eq(1, ClipStore.Search(pool, new SearchFilter("", SnippetsOnly: true)).Count, "snippet filter");
Eq(1, ClipStore.Search(pool, new SearchFilter("", Kind: ClipKind.Image)).Count, "kind filter");
Eq("領収書 合計", ClipStore.Search(pool, new SearchFilter())[0].OcrText,
    "pinned items sort first");
Eq(0, ClipStore.Search(pool, new SearchFilter("存在しない語")).Count, "no match search");

// --- retention & capacity ---
var settings = new AppSettings { RetentionDays = 90 };
var history = new List<ClipItem>
{
    new() { Text = "old", UpdatedAt = now.AddDays(-100) },
    new() { Text = "old pinned", Pinned = true, UpdatedAt = now.AddDays(-100) },
    new() { Text = "old folder", Folder = "保存", UpdatedAt = now.AddDays(-100) },
    new() { Kind = ClipKind.Snippet, Title = "s", Text = "old snippet", UpdatedAt = now.AddDays(-100) },
    new() { Text = "recent", UpdatedAt = now.AddDays(-1) },
};
var removed = ClipStore.Prune(history, settings, now);
Eq(1, removed.Count, "retention removes only expired unpinned");
Eq(4, history.Count, "retention keeps exempt items");

var unlimited = new AppSettings { RetentionDays = 0 };
var history2 = new List<ClipItem> { new() { Text = "ancient", UpdatedAt = now.AddDays(-1000) } };
Eq(0, ClipStore.Prune(history2, unlimited, now).Count, "unlimited retention keeps all");

var capSettings = new AppSettings { RetentionDays = 0, CapacityBytes = 3000 };
var big = new List<ClipItem>
{
    new() { Text = new string('a', 2000), UpdatedAt = now.AddDays(-2) },
    new() { Text = new string('b', 2000), UpdatedAt = now.AddDays(-1) },
    new() { Text = new string('c', 2000), Pinned = true, UpdatedAt = now.AddDays(-3) },
};
ClipStore.Prune(big, capSettings, now);
Check(big.All(i => i.Pinned || i.Text[0] != 'a'), "capacity prunes oldest unpinned first");
Check(big.Any(i => i.Pinned), "capacity never prunes pinned");

// --- snippet expansion ---
var expanded = TextTransforms.ExpandSnippet("{date} {time} {datetime}", now);
Check(expanded.Contains("2027年1月1日"), $"snippet date expands ({expanded})");
Check(expanded.Contains("12:34"), "snippet time expands");
Eq("2027-01-01", TextTransforms.ExpandSnippet("{date:yyyy-MM-dd}", now),
    "snippet custom format");
Eq("そのまま", TextTransforms.ExpandSnippet("そのまま", now), "snippet without placeholder");

// --- OCR transforms ---
Eq("一行目 二行目 三行目", TextTransforms.OneLine("一行目\n  二行目\r\n三行目"), "one-line");
Eq("これはテストです", TextTransforms.RemoveSpacesBetweenJapanese("これ は テス ト です"),
    "remove spaces between Japanese");
Eq("Clip Note は便利", TextTransforms.RemoveSpacesBetweenJapanese("Clip Note は便利"),
    "keep spaces around ASCII");
var sample = "連絡先 taro@example.co.jp 電話 090-1234-5678 サイト https://example.com/path。日付 2027年1月15日";
Eq("taro@example.co.jp", TextTransforms.ExtractEmails(sample)[0], "extract email");
Eq("090-1234-5678", TextTransforms.ExtractPhones(sample)[0], "extract phone");
Eq("https://example.com/path", TextTransforms.ExtractUrls(sample)[0], "extract url");
Eq("2027年1月15日", TextTransforms.ExtractDates(sample)[0], "extract date");
Check(TextTransforms.ExtractContacts(sample).Contains("メール:"), "extract contacts labeled");
Eq("請求書\n合計 10000円", TextTransforms.CleanOcrText("請 求 書 \r\n 合計 10000円 "),
    "clean OCR text");

// --- hotkey parsing ---
Check(HotkeySpec.TryParse("Ctrl+Alt+V", out var hk), "hotkey parse Ctrl+Alt+V");
Eq(HotkeySpec.ModControl | HotkeySpec.ModAlt | HotkeySpec.ModNoRepeat, hk.Modifiers,
    "hotkey modifiers");
Eq((uint)'V', hk.VirtualKey, "hotkey virtual key");
Check(HotkeySpec.TryParse("Win+Alt+S", out _), "hotkey parse Win+Alt+S");
Check(HotkeySpec.TryParse("Ctrl+Alt+Space", out var hkSpace) && hkSpace.VirtualKey == 0x20,
    "hotkey parse Space");
Check(!HotkeySpec.TryParse("V", out _), "hotkey without modifier rejected");
Check(!HotkeySpec.TryParse("", out _), "empty hotkey rejected");
Check(!HotkeySpec.TryParse("Ctrl+Alt+?", out _), "unknown key rejected");

// --- settings exclusion ---
var s2 = new AppSettings { ExcludedApps = { "KeePass", "1Password.exe" } };
Check(s2.IsAppExcluded("keepass"), "excluded app case-insensitive");
Check(s2.IsAppExcluded("1Password"), "excluded app .exe suffix");
Check(!s2.IsAppExcluded("notepad"), "non-excluded app");

// --- export crypto ---
var plain = Encoding.UTF8.GetBytes("秘密の履歴データ {\"a\":1}");
var encrypted = ExportCrypto.Encrypt(plain, "correct horse");
Check(!encrypted.AsSpan().SequenceEqual(plain), "export is not plaintext");
Eq(Encoding.UTF8.GetString(plain),
    Encoding.UTF8.GetString(ExportCrypto.Decrypt(encrypted, "correct horse")),
    "export round-trip");
var wrongThrew = false;
try { ExportCrypto.Decrypt(encrypted, "wrong"); }
catch (InvalidDataException) { wrongThrew = true; }
Check(wrongThrew, "export wrong passphrase rejected");
var garbageThrew = false;
try { ExportCrypto.Decrypt(new byte[] { 1, 2, 3 }, "x"); }
catch (InvalidDataException) { garbageThrew = true; }
Check(garbageThrew, "export garbage rejected");

// --- JSON round-trip ---
var data = new ClipData
{
    Items = { new ClipItem { Kind = ClipKind.Image, OcrText = "文字", Pinned = true } },
    Settings = new AppSettings { RetentionDays = 30, ExcludedApps = { "KeePass" } },
};
var restored = ClipData.FromJson(data.ToJson());
Eq(1, restored.Items.Count, "json items round-trip");
Eq(ClipKind.Image, restored.Items[0].Kind, "json kind round-trip");
Eq(30, restored.Settings.RetentionDays, "json settings round-trip");

// --- display title ---
Eq("画像", new ClipItem { Kind = ClipKind.Image }.DisplayTitle, "image title fallback");
Eq("OCR見出し", new ClipItem { Kind = ClipKind.Image, OcrText = "OCR見出し\n本文" }.DisplayTitle,
    "image title from OCR");
Eq("a.txt, b.png",
    new ClipItem { Kind = ClipKind.FilePaths, FilePaths = { @"C:\x\a.txt", @"C:\y\b.png" } }
        .DisplayTitle.Replace('\\', '/').Replace("C:/x/", "").Replace("C:/y/", ""),
    "file paths title");


// --- hotkey recording (key press -> canonical string) ---
Eq("Ctrl+Alt+V", HotkeySpec.FromKeys(true, true, false, false, 'V'),
    "record Ctrl+Alt+V");
Eq("Ctrl+Shift+F5", HotkeySpec.FromKeys(true, false, true, false, 0x74),
    "record Ctrl+Shift+F5");
Eq("Win+Alt+Space", HotkeySpec.FromKeys(false, true, false, true, 0x20),
    "record Win+Alt+Space");
Eq("Ctrl+Semicolon", HotkeySpec.FromKeys(true, false, false, false, 0xBA),
    "record Ctrl+Semicolon");
Eq("Alt+Num1", HotkeySpec.FromKeys(false, true, false, false, 0x61),
    "record Alt+Num1");
Check(HotkeySpec.FromKeys(false, false, false, false, 'V') is null,
    "record without modifier rejected");
Check(HotkeySpec.FromKeys(true, false, false, false, 0x11) is null,
    "record modifier itself rejected");
Check(HotkeySpec.FromKeys(true, false, false, false, 0x1B) is null,
    "record Esc rejected");
Check(HotkeySpec.FromKeys(true, false, false, false, 0x5B) is null,
    "record Win key itself rejected");
foreach (var recorded in new[]
         { "Ctrl+Alt+V", "Ctrl+Shift+F5", "Win+Alt+Space", "Ctrl+Semicolon",
           "Alt+Num1", "Ctrl+Alt+PageDown", "Shift+BracketLeft" })
    Check(HotkeySpec.TryParse(recorded, out _), $"recorded hotkey parses: {recorded}");
Check(HotkeySpec.TryParse("Ctrl+Alt+Num0", out var hkNum) && hkNum.VirtualKey == 0x60,
    "parse Num0 virtual key");

// --- double-tap detector ---
bool Tap(DoubleTapDetector d, int vk, long downAt, long upAt)
{
    d.OnKeyDown(vk, downAt);
    return d.OnKeyUp(vk, upAt);
}
var ctrl = new DoubleTapDetector(DoubleTapModifier.Ctrl);
Check(!Tap(ctrl, 0xA2, 0, 80), "double-tap first tap does not fire");
Check(Tap(ctrl, 0xA2, 200, 280), "double-tap second tap fires");
Check(!Tap(ctrl, 0xA2, 400, 480), "double-tap resets after firing");

var slow = new DoubleTapDetector(DoubleTapModifier.Ctrl);
Tap(slow, 0x11, 0, 80);
Check(!Tap(slow, 0x11, 600, 680), "double-tap gap over 400ms does not fire");
Check(Tap(slow, 0x11, 800, 880), "double-tap re-arms after slow tap");

var chord = new DoubleTapDetector(DoubleTapModifier.Ctrl);
Tap(chord, 0xA2, 0, 80);
chord.OnKeyDown(0xA2, 200);
chord.OnKeyDown('C', 220); // Ctrl+C chord interrupts
chord.OnKeyUp('C', 260);
Check(!chord.OnKeyUp(0xA2, 300), "double-tap chord does not fire");
Check(!Tap(chord, 0xA2, 400, 480), "double-tap chord voids first tap");

var otherMod = new DoubleTapDetector(DoubleTapModifier.Ctrl);
Tap(otherMod, 0xA2, 0, 80);
otherMod.OnKeyDown(0xA0, 200); // Shift in between
otherMod.OnKeyUp(0xA0, 260);
Check(!Tap(otherMod, 0xA2, 320, 400), "double-tap other modifier resets");

var longPress = new DoubleTapDetector(DoubleTapModifier.Shift);
Tap(longPress, 0xA0, 0, 80);
Check(!Tap(longPress, 0xA0, 200, 900), "double-tap long press does not fire");
Check(!Tap(longPress, 0xA0, 1000, 1080), "double-tap long press voids first tap");

var alt = new DoubleTapDetector(DoubleTapModifier.Alt);
Tap(alt, 0xA4, 0, 60);
Check(Tap(alt, 0xA5, 180, 240), "double-tap left then right Alt fires");
Check(!Tap(alt, 0xA2, 300, 360), "double-tap ignores non-target modifier");

var repeat = new DoubleTapDetector(DoubleTapModifier.Ctrl);
repeat.OnKeyDown(0xA2, 0);
repeat.OnKeyDown(0xA2, 50); // auto-repeat
Check(!repeat.OnKeyUp(0xA2, 90), "double-tap auto-repeat counts as one tap");
Check(Tap(repeat, 0xA2, 200, 280), "double-tap after auto-repeat fires");

// --- accent color ---
Eq(new Rgb(0x00, 0x78, 0xD7), Rgb.FromArgbDword(0xFF0078D7),
    "accent from DWM ARGB");
Eq(new Rgb(0x00, 0x78, 0xD7), Rgb.FromAbgrDword(0xFFD77800),
    "accent from registry ABGR");
Check(new Rgb(0x4C, 0xC2, 0xFF).PreferBlackText, "light accent prefers black text");
Check(!new Rgb(0x00, 0x67, 0xC0).PreferBlackText, "dark accent prefers white text");
Eq(new Rgb(128, 128, 128),
    new Rgb(0, 0, 0).Blend(new Rgb(255, 255, 255), 0.5), "blend midpoint");
Check(new Rgb(0x10, 0x10, 0x10).AdjustedForBackground(darkBackground: true).Luminance > 90,
    "dark accent lightened for dark background");
Check(new Rgb(0xF0, 0xF0, 0xF0).AdjustedForBackground(darkBackground: false).Luminance < 210,
    "light accent darkened for light background");
Eq(new Rgb(0x00, 0x78, 0xD7),
    new Rgb(0x00, 0x78, 0xD7).AdjustedForBackground(darkBackground: false),
    "mid accent unchanged");


// --- annotation state (F18) ---
var anno = new AnnotationState();
Eq(AnnotationTool.Laser, anno.Tool, "annotation starts as laser");
Check(anno.IsClickThrough, "laser is click-through");
Check(anno.SelectToolByDigit(2), "digit 2 selects a tool");
Eq(AnnotationTool.Pen, anno.Tool, "digit 2 is pen");
Check(!anno.IsClickThrough, "pen is not click-through");
Check(anno.SelectToolByDigit(7), "digit 7 selects a tool");
Eq(AnnotationTool.Spotlight, anno.Tool, "digit 7 is spotlight");
Check(anno.IsClickThrough, "spotlight is click-through");
Check(!anno.SelectToolByDigit(0), "digit 0 rejected");
Check(!anno.SelectToolByDigit(8), "digit 8 rejected");
Check(anno.SelectColorByKey('g', shift: false), "color key G accepted");
Eq("緑", anno.Color.Name, "color key G is green");
Eq(AnnotationTool.Spotlight, anno.Tool, "plain color key keeps tool");
Check(anno.SelectColorByKey('Y', shift: true), "shift color key accepted");
Eq("黄", anno.Color.Name, "shift+Y is yellow");
Eq(AnnotationTool.Highlighter, anno.Tool, "shift+color switches to highlighter");
Check(!anno.SelectColorByKey('Z', shift: false), "unknown color key rejected");
Eq(AnnotationPalette.HighlighterAlpha, anno.EffectiveAlpha, "highlighter alpha");
Check(anno.EffectiveWidth > anno.Width, "highlighter wider than pen");
anno.SelectTool(AnnotationTool.Pen);
Eq((byte)0xFF, anno.EffectiveAlpha, "pen alpha opaque");
var widthBefore = anno.WidthIndex;
anno.CycleWidth(1); anno.CycleWidth(1); anno.CycleWidth(1);
Eq(widthBefore, anno.WidthIndex, "width cycles through 3 steps");
anno.CycleWidth(-1);
Eq((widthBefore + 2) % 3, anno.WidthIndex, "width cycles backwards");
Check(!anno.UndoStroke(), "undo with no strokes is false");
Check(!anno.AddStroke(), "stroke under cap keeps oldest");
Check(anno.UndoStroke(), "undo removes stroke");
Eq(0, anno.StrokeCount, "stroke count after undo");
var capped = new AnnotationState();
var dropped = false;
for (var i = 0; i < AnnotationPalette.MaxStrokes + 5; i++)
    dropped = capped.AddStroke() || dropped;
Check(dropped, "stroke cap drops oldest");
Eq(AnnotationPalette.MaxStrokes, capped.StrokeCount, "stroke count capped");
capped.ClearStrokes();
Eq(0, capped.StrokeCount, "clear strokes");
Eq("Ctrl+Alt+P", new AppSettings().AnnotationHotkey, "annotation hotkey default");

// --- annotation geometry ---
var dim = AnnotationGeometry.SpotlightDimRects(1000, 800, 500, 400, 160);
Eq(4, dim.Count, "spotlight center gives 4 dim rects");
Check(dim.All(r => r.Width > 0 && r.Height > 0), "dim rects positive");
var corner = AnnotationGeometry.SpotlightDimRects(1000, 800, 0, 0, 160);
Check(corner.Count < 4, "spotlight at corner omits empty rects");
Check(corner.All(r => r.X >= 0 && r.Y >= 0 &&
    r.X + r.Width <= 1000 && r.Y + r.Height <= 800), "dim rects clamped");
var head = AnnotationGeometry.ArrowHead(0, 0, 100, 0, 4);
Check(head.X1 < 100 && head.Y1 != 0, "arrow head wing 1 behind tip");
Check(Math.Abs(head.Y1 + head.Y2) < 0.001, "arrow head symmetric");
var zeroHead = AnnotationGeometry.ArrowHead(5, 5, 5, 5, 4);
Eq(5.0, zeroHead.X1, "zero-length arrow head at tip");
Check(AnnotationGeometry.ShouldKeepPoint(0, 0, 3, 0), "point thinning keeps far point");
Check(!AnnotationGeometry.ShouldKeepPoint(0, 0, 1, 1), "point thinning drops near point");

// --- memory format ---
Eq("0 B", MemoryFormat.Bytes(0), "bytes format B");
Eq("1.5 KB", MemoryFormat.Bytes(1536), "bytes format KB");
Eq("2.0 MB", MemoryFormat.Bytes(2 * 1024 * 1024), "bytes format MB");
Eq("1.50 GB", MemoryFormat.Bytes(1536L * 1024 * 1024), "bytes format GB");
Eq("0 B", MemoryFormat.Bytes(-5), "bytes format negative clamped");

Console.WriteLine($"--- {checks - failures}/{checks} passed");
return failures == 0 ? 0 : 1;
