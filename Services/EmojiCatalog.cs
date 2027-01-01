using System;
using System.Collections.Generic;
using System.Linq;
using Emoji.Wpf;

namespace ClipFlow.Services;

public record EmojiEntry(string Glyph, string Name, string Category, string Keywords);

public class EmojiRow
{
    public bool IsHeader { get; init; }
    public string HeaderTitle { get; init; } = string.Empty;
    public List<EmojiEntry> Items { get; init; } = new();
}

public static class EmojiCatalog
{
    private const int ColumnsPerRow = 8;

    public static readonly IReadOnlyList<EmojiEntry> All = BuildCatalog();

    private static List<EmojiEntry> BuildCatalog()
    {
        var list = new List<EmojiEntry>();
        var seen = new HashSet<string>();

        foreach (var e in EmojiData.AllEmoji)
        {
            if (string.IsNullOrWhiteSpace(e.Text)) continue;
            if (!seen.Add(e.Text)) continue;

            string groupName = e.Group?.Name ?? string.Empty;
            string cat = MapGroup(groupName);
            string name = string.IsNullOrWhiteSpace(e.Name) ? e.Text : e.Name;
            string kw = $"{name} {groupName} {e.SubGroup?.Name}".ToLowerInvariant();
            list.Add(new EmojiEntry(e.Text, name, cat, kw));
        }

        return list;
    }

    private static string MapGroup(string? group)
    {
        if (string.IsNullOrWhiteSpace(group)) return "Symbols";
        if (group.Contains("Smileys", StringComparison.OrdinalIgnoreCase) ||
            group.Contains("People", StringComparison.OrdinalIgnoreCase))
            return "Smileys & People";
        if (group.Contains("Animals", StringComparison.OrdinalIgnoreCase) ||
            group.Contains("Nature", StringComparison.OrdinalIgnoreCase))
            return "Animals & Nature";
        if (group.Contains("Food", StringComparison.OrdinalIgnoreCase))
            return "Food & Drink";
        if (group.Contains("Activities", StringComparison.OrdinalIgnoreCase))
            return "Activities";
        if (group.Contains("Travel", StringComparison.OrdinalIgnoreCase))
            return "Travel & Places";
        if (group.Contains("Objects", StringComparison.OrdinalIgnoreCase))
            return "Objects";
        if (group.Contains("Flags", StringComparison.OrdinalIgnoreCase))
            return "Flags";
        return "Symbols";
    }

    public static List<EmojiRow> GetVirtualizedRows(string query, IEnumerable<string> recentGlyphs)
    {
        var rows = new List<EmojiRow>();
        var q = query?.Trim() ?? string.Empty;

        if (string.IsNullOrEmpty(q))
        {
            var recentList = recentGlyphs
                .Select(g => All.FirstOrDefault(e => e.Glyph == g) ?? new EmojiEntry(g, g, "Recent", ""))
                .ToList();

            if (recentList.Count > 0)
                AddSectionRows(rows, "Recently Used", recentList);

            var order = new[]
            {
                "Smileys & People",
                "Animals & Nature",
                "Food & Drink",
                "Activities",
                "Travel & Places",
                "Objects",
                "Symbols",
                "Flags"
            };

            foreach (var cat in order)
            {
                var items = All.Where(e => e.Category == cat).ToList();
                if (items.Count > 0)
                    AddSectionRows(rows, cat, items);
            }
        }
        else
        {
            var matches = All.Where(e =>
                e.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                e.Glyph.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

            if (matches.Count > 0)
                AddSectionRows(rows, $"Search Results ({matches.Count})", matches);
        }

        return rows;
    }

    private static void AddSectionRows(List<EmojiRow> rows, string title, List<EmojiEntry> items)
    {
        rows.Add(new EmojiRow { IsHeader = true, HeaderTitle = title });
        for (int i = 0; i < items.Count; i += ColumnsPerRow)
        {
            int count = Math.Min(ColumnsPerRow, items.Count - i);
            rows.Add(new EmojiRow
            {
                IsHeader = false,
                Items = items.GetRange(i, count)
            });
        }
    }
}
