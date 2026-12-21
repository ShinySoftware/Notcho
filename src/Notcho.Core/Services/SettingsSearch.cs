using System.Globalization;
using System.Text;

namespace Notcho.Services;

/// <summary>Something Settings' search can find: a page of Settings, or a feature that opens one.</summary>
/// <param name="Name">What the result chip says: the page's title or the tab's name.</param>
/// <param name="Page">The Settings page it opens, by id: its own, or Tabs for a tab without one.</param>
/// <param name="Keywords">Other words it's found by, comma separated (see <see cref="Chips.TabOptions.Keywords"/>).</param>
public sealed record SettingsSearchEntry(string Name, string Page, string Keywords);

/// <summary>
/// Settings' search: finds pages and features by their names and by the other words they give (Mirror for "capture",
/// as it captures the camera). Every word typed has to start a word of the name or the keywords, ignoring case and
/// accents, so "screen rec" finds "screen recording" and "écran" finds "ecran".
/// </summary>
public static class SettingsSearch
{
    /// <summary>
    /// What <paramref name="query"/> finds, in the order given: nothing for an empty query. Entries named the same
    /// opening the same page are one result, with both their keywords.
    /// </summary>
    public static IReadOnlyList<SettingsSearchEntry> Find(IEnumerable<SettingsSearchEntry> entries, string? query)
    {
        var terms = Words(query ?? "");
        if (terms.Count == 0)
            return [];
        return Merge(entries).Where(e => Matches(e, terms)).ToList();
    }

    /// <summary>
    /// Whether <paramref name="query"/> is a search at all: it has a letter or digit in it once trimmed. Spaces or
    /// punctuation alone search for nothing, so the list shows as it was rather than "nothing found".
    /// </summary>
    public static bool IsSearch(string? query) => Words(query ?? "").Count > 0;

    /// <summary>One entry per name and page, keeping the first's place and adding the others' keywords to it.</summary>
    public static IReadOnlyList<SettingsSearchEntry> Merge(IEnumerable<SettingsSearchEntry> entries)
    {
        var merged = new List<SettingsSearchEntry>();
        foreach (var entry in entries.Where(e => !String.IsNullOrWhiteSpace(e.Name)))
        {
            var index = merged.FindIndex(m => m.Page == entry.Page && Fold(m.Name) == Fold(entry.Name));
            if (index < 0)
                merged.Add(entry);
            else
                merged[index] = merged[index] with { Keywords = merged[index].Keywords + "," + entry.Keywords };
        }
        return merged;
    }

    static bool Matches(SettingsSearchEntry entry, IReadOnlyList<string> terms)
    {
        var words = Words(entry.Name).Concat(Words(entry.Keywords)).ToList();
        return terms.All(term => words.Any(word => word.StartsWith(term, StringComparison.Ordinal)));
    }

    /// <summary>The words in some text, folded: lower case, without accents, split at anything not a letter or digit.</summary>
    internal static List<string> Words(string text)
        => Fold(text)
            .SplitWhere(c => !Char.IsLetterOrDigit(c))
            .ToList();

    /// <summary>Lower case and without accents, so "Écran" and "ecran" are the same word.</summary>
    static string Fold(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var kept = decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
        return new string(kept.ToArray()).Normalize(NormalizationForm.FormC);
    }

    static string[] SplitWhere(this string text, Func<char, bool> separator)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var c in text)
        {
            if (separator(c))
            {
                if (word.Length > 0)
                    words.Add(word.ToString());
                word.Clear();
            }
            else
            {
                word.Append(c);
            }
        }
        if (word.Length > 0)
            words.Add(word.ToString());
        return words.ToArray();
    }
}
