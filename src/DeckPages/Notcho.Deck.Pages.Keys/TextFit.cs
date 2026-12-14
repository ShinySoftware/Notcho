using System.Globalization;

namespace Notcho.Deck.Pages.Keys;

/// <summary>
/// How wide text runs in the phone's system font (SF Pro Text on an iPhone, semibold), in ems, worked out from its letters: the
/// keys' CSS divides the room on a key by it, so a long word ("Presentation" on an 8 × 4 deck's small keys) is set a little
/// smaller until it fits across rather than breaking in the middle, as the notch's keys do (DeckViews.LabelFontSize). An
/// estimate, kept on the wide side, with no measuring in the browser: the label is laid out once, at the right size.
/// </summary>
public static class TextFit
{
    /// <summary>The widest word of a label, in ems; 0 for none.</summary>
    public static double LongestWord(string? text)
        => String.IsNullOrWhiteSpace(text) ? 0 : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Max(Width);

    /// <summary>The whole of a short text (a key's live value), in ems.</summary>
    public static double Width(string? text) => String.IsNullOrEmpty(text) ? 0 : text.Sum(Width);

    /// <summary>A width as the keys' CSS takes it (<c>--label-fit</c>, <c>--value-fit</c>), whatever the phone's language.</summary>
    public static string Css(double ems) => Math.Round(Math.Max(ems, 0.5), 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A letter's width in ems, as SF Pro Text (the system font below 20 points, wider than SF Pro Display) sets it at a
    /// key label's 8 to 14 pixels, semibold, rounded up a little.
    /// </summary>
    static double Width(char c) => c switch
    {
        'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' => 0.32,
        't' or 'f' or 'r' or ' ' or '(' or ')' or '-' => 0.45,
        'm' or 'M' or 'W' or '%' or '@' => 0.95,
        'w' => 0.86,
        >= '0' and <= '9' => 0.70,
        >= 'A' and <= 'Z' => 0.74,
        >= 'a' and <= 'z' => 0.64,
        // Anything else (accented letters, symbols, other scripts): a wide guess, so it never runs over.
        _ => char.IsLetter(c) && c < '\u0250' ? 0.66 : 1.0
    };
}
