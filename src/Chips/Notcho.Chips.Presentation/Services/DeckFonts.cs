using Shiny.Controls.Office.Presentation;
using Shiny.Controls.Office.Skia;
using Shiny.Controls.Office.Text;
using SkiaSharp;

namespace Notcho.Services;

/// <summary>
/// The fonts a deck's slides are set in that this computer doesn't have, for the deck card's warning: the renderer draws
/// their text in a stand-in, so lines may break where they didn't in PowerPoint. A font counts as there when it's
/// installed, registered with the renderer (the fonts Notcho ships), or one of the few with a stand-in made to its
/// measurements (Carlito for Calibri, Caladea for Cambria), which keeps the lines as they were.
/// </summary>
public static class DeckFonts
{
    /// <summary>Fonts with a stand-in made to the same measurements, so a deck set in them lays out the same without them.</summary>
    static readonly Dictionary<string, string> SameMeasurements = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Calibri"] = "Carlito",
        ["Calibri Light"] = "Carlito",
        ["Cambria"] = "Caladea"
    };

    /// <summary>The families the slides' text is set in, each once, in the order they first come.</summary>
    public static IReadOnlyList<string> Used(SlideDeck deck)
        => deck.Slides
            .SelectMany(s => s.Shapes)
            .SelectMany(Bodies)
            .SelectMany(b => b.Paragraphs)
            .SelectMany(p => p.Runs)
            .Where(r => !r.IsBreak && !String.IsNullOrWhiteSpace(r.Text) && !String.IsNullOrWhiteSpace(r.Style.FontFamily))
            .Select(r => r.Style.FontFamily.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Of <paramref name="used"/>, those this computer can't draw as they are, by <paramref name="has"/> (whether a family
    /// is installed or registered): a family whose same-measurements stand-in it has is drawn right, so isn't one.
    /// </summary>
    public static IReadOnlyList<string> Missing(IEnumerable<string> used, Func<string, bool> has)
        => used
            .Where(f => !has(f))
            .Where(f => !(SameMeasurements.TryGetValue(f, out var standIn) && has(standIn)))
            .ToList();

    /// <summary>The deck's fonts this computer doesn't have.</summary>
    public static IReadOnlyList<string> Missing(SlideDeck deck) => Missing(Used(deck), Has);

    /// <summary>
    /// Whether the renderer finds the family itself: registered with it, or installed. SkiaSharp hands back its default
    /// for a family it doesn't have rather than nothing, so an installed one is one whose name comes back.
    /// </summary>
    static bool Has(string family)
    {
        if (OfficeFontRegistry.Default.Contains(family))
            return true;
        using var typeface = SKTypeface.FromFamilyName(family);
        return typeface != null && String.Equals(typeface.FamilyName, family, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A shape's text, and its table's cells'.</summary>
    static IEnumerable<ShapeTextBody> Bodies(SlideShape shape)
    {
        if (shape.Text is { } text)
            yield return text;
        if (shape.Table is { } table)
        {
            foreach (var cell in table.Rows.SelectMany(r => r).Where(c => c.Text != null && !c.IsMerged))
                yield return cell.Text!;
        }
    }
}
