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

Console.WriteLine($"--- {checks - failures}/{checks} passed");
return failures == 0 ? 0 : 1;
