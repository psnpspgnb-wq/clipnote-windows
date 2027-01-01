namespace ClipNote.Core;

public sealed record SearchFilter(
    string Query = "",
    ClipKind? Kind = null,
    string? Folder = null,
    bool PinnedOnly = false,
    bool SnippetsOnly = false);

public static class ClipStore
{
    /// <summary>Adds an item, or touches the existing identical one (dedupe by hash).
    /// Snippets are never deduped against history. Returns the stored item.</summary>
    public static ClipItem AddOrTouch(List<ClipItem> items, ClipItem candidate, DateTimeOffset now)
    {
        candidate.Hash = candidate.ComputeHash();
        if (candidate.Kind != ClipKind.Snippet)
        {
            var existing = items.FirstOrDefault(i =>
                i.Kind != ClipKind.Snippet && i.Hash == candidate.Hash);
            if (existing is not null)
            {
                existing.UpdatedAt = now;
                if (!string.IsNullOrWhiteSpace(candidate.SourceApp))
                {
                    existing.SourceApp = candidate.SourceApp;
                    existing.SourceTitle = candidate.SourceTitle;
                }
                if (string.IsNullOrWhiteSpace(existing.OcrText) &&
                    !string.IsNullOrWhiteSpace(candidate.OcrText))
                    existing.OcrText = candidate.OcrText;
                return existing;
            }
        }
        candidate.CreatedAt = now;
        candidate.UpdatedAt = now;
        items.Add(candidate);
        return candidate;
    }

    public static IReadOnlyList<ClipItem> Search(IEnumerable<ClipItem> items, SearchFilter filter)
    {
        var terms = (filter.Query ?? "")
            .Split(new[] { ' ', '\t', '\u3000', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        return items
            .Where(i => filter.Kind is null || i.Kind == filter.Kind)
            .Where(i => !filter.PinnedOnly || i.Pinned)
            .Where(i => !filter.SnippetsOnly || i.Kind == ClipKind.Snippet)
            .Where(i => string.IsNullOrWhiteSpace(filter.Folder) ||
                        string.Equals(i.Folder, filter.Folder, StringComparison.OrdinalIgnoreCase))
            .Where(i => terms.All(t => Matches(i, t)))
            .OrderByDescending(i => i.Pinned)
            .ThenByDescending(i => i.UpdatedAt)
            .ToList();
    }

    private static bool Matches(ClipItem item, string term)
    {
        bool Has(string? s) => !string.IsNullOrEmpty(s) &&
            s.Contains(term, StringComparison.OrdinalIgnoreCase);
        return Has(item.Text) || Has(item.OcrText) || Has(item.Title) ||
               Has(item.Folder) || Has(item.SourceApp) ||
               item.Tags.Any(Has) || item.FilePaths.Any(Has);
    }

    /// <summary>Applies retention-period and capacity pruning. Pinned / foldered /
    /// snippet items are exempt. Returns removed items.</summary>
    public static IReadOnlyList<ClipItem> Prune(
        List<ClipItem> items, AppSettings settings, DateTimeOffset now)
    {
        var removed = new List<ClipItem>();
        if (settings.RetentionDays > 0)
        {
            var cutoff = now.AddDays(-settings.RetentionDays);
            foreach (var item in items
                         .Where(i => !i.IsExemptFromAutoDelete && i.UpdatedAt < cutoff)
                         .ToList())
            {
                items.Remove(item);
                removed.Add(item);
            }
        }
        if (settings.CapacityBytes > 0)
        {
            while (items.Sum(i => i.PayloadBytes) > settings.CapacityBytes)
            {
                var oldest = items.Where(i => !i.IsExemptFromAutoDelete)
                    .OrderBy(i => i.UpdatedAt).FirstOrDefault();
                if (oldest is null) break;
                items.Remove(oldest);
                removed.Add(oldest);
            }
        }
        return removed;
    }

    public static long TotalBytes(IEnumerable<ClipItem> items) =>
        items.Sum(i => i.PayloadBytes);
}
