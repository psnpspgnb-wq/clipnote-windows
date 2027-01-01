using System.Globalization;
using System.Text.RegularExpressions;

namespace ClipNote.Core;

public static partial class TextTransforms
{
    /// <summary>Expands {date} {time} {datetime} and {date:FORMAT} / {time:FORMAT}
    /// placeholders using Japanese culture.</summary>
    public static string ExpandSnippet(string template, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(template)) return template;
        var ja = CultureInfo.GetCultureInfo("ja-JP");
        var result = CustomPlaceholderRegex().Replace(template, m =>
        {
            var kind = m.Groups[1].Value;
            var format = m.Groups[2].Value;
            try { return now.ToString(format, ja); }
            catch (FormatException) { return m.Value; }
        });
        return result
            .Replace("{datetime}", now.ToString("yyyy年M月d日(ddd) HH:mm", ja))
            .Replace("{date}", now.ToString("yyyy年M月d日(ddd)", ja))
            .Replace("{time}", now.ToString("HH:mm", ja));
    }

    /// <summary>Collapses all line breaks and runs of whitespace into single spaces.</summary>
    public static string OneLine(string text) =>
        WhitespaceRegex().Replace(text ?? "", " ").Trim();

    /// <summary>Removes spaces that OCR tends to insert between Japanese characters,
    /// while keeping spaces around ASCII words.</summary>
    public static string RemoveSpacesBetweenJapanese(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // Space between two CJK/kana characters, or between CJK and Japanese
        // punctuation. Repeat: matches overlap ("これ は テス ト" needs two passes).
        var result = text;
        string previous;
        do
        {
            previous = result;
            result = JapaneseSpaceRegex().Replace(result, "$1$2");
        } while (result != previous);
        return result;
    }

    public static string CleanOcrText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(l => RemoveSpacesBetweenJapanese(l.Trim()));
        return string.Join("\n", lines).Trim();
    }

    public static IReadOnlyList<string> ExtractUrls(string text) =>
        Distinct(UrlRegex().Matches(text ?? "").Select(m => m.Value.TrimEnd('.', ',', ')', ']', '」')));

    public static IReadOnlyList<string> ExtractEmails(string text) =>
        Distinct(EmailRegex().Matches(text ?? "").Select(m => m.Value));

    public static IReadOnlyList<string> ExtractPhones(string text) =>
        Distinct(PhoneRegex().Matches(text ?? "").Select(m => m.Value));

    public static IReadOnlyList<string> ExtractDates(string text) =>
        Distinct(DateRegex().Matches(text ?? "").Select(m => m.Value));

    /// <summary>Labeled extraction used by the OCR result window.</summary>
    public static string ExtractContacts(string text)
    {
        var parts = new List<string>();
        void Add(string label, IReadOnlyList<string> values)
        {
            if (values.Count > 0) parts.Add(label + ": " + string.Join(", ", values));
        }
        Add("URL", ExtractUrls(text));
        Add("メール", ExtractEmails(text));
        Add("電話", ExtractPhones(text));
        Add("日付", ExtractDates(text));
        return string.Join("\n", parts);
    }

    private static IReadOnlyList<string> Distinct(IEnumerable<string> values)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var v in values)
            if (seen.Add(v)) list.Add(v);
        return list;
    }

    [GeneratedRegex(@"\{(date|time|datetime):([^}]+)\}")]
    private static partial Regex CustomPlaceholderRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    // CJK unified, hiragana, katakana, fullwidth punctuation on both sides of spaces.
    [GeneratedRegex(@"([\u3040-\u30FF\u3400-\u9FFF\uFF00-\uFF60])[ \u3000]+([\u3040-\u30FF\u3400-\u9FFF\uFF00-\uFF60])")]
    private static partial Regex JapaneseSpaceRegex();

    [GeneratedRegex(@"https?://[^\s<>""'）】」。、・！？\u3040-\u30FF\u3400-\u9FFF]+")]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?:\+81[-\s]?|0)\d{1,4}[-\s]\d{1,4}[-\s]\d{3,4}|0\d{9,10}")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\d{4}年\d{1,2}月\d{1,2}日|\d{4}[/\-]\d{1,2}[/\-]\d{1,2}|\d{1,2}月\d{1,2}日")]
    private static partial Regex DateRegex();
}
