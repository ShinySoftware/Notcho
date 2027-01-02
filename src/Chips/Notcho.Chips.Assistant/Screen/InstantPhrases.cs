using System.Globalization;
using System.Text;
using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>What an instant phrase asks for.</summary>
public enum InstantKind
{
    ScrollDown,
    ScrollUp,
    Back,
    Forward,
    NextTab,
    PreviousTab,
    ZoomIn,
    ZoomOut,
    Open,
    Keys,
    Press
}

/// <summary>
/// An instant phrase read: what it asks for, how many times (a scroll's steps), and what it names (the app to open, the
/// keys, or the control's label).
/// </summary>
sealed record InstantPhrase(InstantKind Kind, int Amount = 1, string? What = null)
{
    /// <summary>It needs the real keyboard (Drive): going back and forth, tabs, zoom and keys are shortcuts.</summary>
    public bool NeedsKeys => this.Kind is InstantKind.Back or InstantKind.Forward or InstantKind.NextTab or InstantKind.PreviousTab
        or InstantKind.ZoomIn or InstantKind.ZoomOut or InstantKind.Keys;
}

/// <summary>
/// Short requests the Screen does at once, never sent to a model: "scroll down", "go back", "next tab", "zoom in", "open
/// Safari", "press command T", "click Send", in the person's language. Every phrase is a line of
/// <c>InstantPhrases.resx</c> (alternatives between <c>|</c>), so each language says them its own way; matching is whole
/// phrases (or a phrase's start and what it names), without case, accents or the punctuation round it, so only a request
/// that's nothing but the command is taken. Anything else goes to the model as it always did.
/// </summary>
sealed class InstantPhrases(InstantPhrasesLocalized l)
{
    /// <summary>The most steps a spoken scroll takes.</summary>
    public const int MostScroll = 20;

    /// <summary>What <paramref name="said"/> asks for, when it's an instant phrase; null when it's for the model.</summary>
    public InstantPhrase? Read(string? said)
    {
        var text = Plain(said);
        if (text.Length == 0)
            return null;
        foreach (var (kind, phrases) in new[]
        {
            (InstantKind.ScrollDown, l.ScrollDown), (InstantKind.ScrollUp, l.ScrollUp), (InstantKind.Back, l.Back),
            (InstantKind.Forward, l.Forward), (InstantKind.NextTab, l.NextTab), (InstantKind.PreviousTab, l.PreviousTab),
            (InstantKind.ZoomIn, l.ZoomIn), (InstantKind.ZoomOut, l.ZoomOut)
        })
        {
            var found = Alternatives(phrases).Select(p => Counted(text, p)).FirstOrDefault(n => n != null);
            if (found is { } times)
                return new InstantPhrase(kind, Math.Clamp(times, 1, MostScroll));
        }
        if (After(text, l.Open) is { } app)
            return new InstantPhrase(InstantKind.Open, What: Original(said!, app));
        if (After(text, l.PressKeys) is { } keys && this.Combo(keys) is { } combo)
            return new InstantPhrase(InstantKind.Keys, What: combo);
        if (After(text, l.Click) is { } label)
            return new InstantPhrase(InstantKind.Press, What: label);
        return null;
    }

    /// <summary>
    /// The screen steps that do it, one a line as <c>screen_act</c> takes them: a scroll of the window, a shortcut
    /// (each system's own for going back, forward and zooming), or a press of the latest look's control that carries
    /// the label (one exactly so before one that holds it). Null when there's nothing to do it with (no such control);
    /// an Open isn't steps, it's the launcher's.
    /// </summary>
    public static IReadOnlyList<string>? Steps(InstantPhrase phrase, bool mac, IReadOnlyList<ScreenElement> controls)
    {
        string? line = phrase.Kind switch
        {
            InstantKind.ScrollDown => $"scroll down {phrase.Amount}",
            InstantKind.ScrollUp => $"scroll up {phrase.Amount}",
            InstantKind.Back => mac ? "key cmd+[" : "key alt+left",
            InstantKind.Forward => mac ? "key cmd+]" : "key alt+right",
            InstantKind.NextTab => "key ctrl+tab",
            InstantKind.PreviousTab => "key ctrl+shift+tab",
            InstantKind.ZoomIn => "key cmd+=",
            InstantKind.ZoomOut => "key cmd+-",
            InstantKind.Keys => $"key {phrase.What}",
            InstantKind.Press => Control(phrase.What ?? "", controls) is { } control ? $"press {control.Id}" : null,
            _ => null
        };
        return line == null ? null : [line];
    }

    /// <summary>The control a spoken label names: one labelled exactly so, else the first whose label holds it.</summary>
    static ScreenElement? Control(string label, IReadOnlyList<ScreenElement> controls)
    {
        var wanted = Plain(label);
        var usable = controls.Where(c => c.Enabled && !c.Secure && c.Label is { Length: > 0 }).ToList();
        return usable.FirstOrDefault(c => Plain(c.Label) == wanted)
            ?? usable.FirstOrDefault(c => (" " + Plain(c.Label) + " ").Contains(" " + wanted + " ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Spoken keys as <c>screen_act</c> writes them: each word a modifier from the language's list, then one key (a
    /// letter, a digit, or a named key), so "command shift T" is <c>cmd+shift+t</c>. Null when it isn't keys.
    /// </summary>
    string? Combo(string spoken)
    {
        var modifiers = Pairs(l.ModifierWords);
        var named = Pairs(l.KeyWords);
        var words = spoken.Replace('+', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Length > 4)
            return null;
        var parts = new List<string>();
        foreach (var word in words[..^1])
        {
            if (!modifiers.TryGetValue(word, out var modifier))
                return null;
            parts.Add(modifier);
        }
        var last = words[^1];
        var key = named.TryGetValue(last, out var name) ? name
            : last.Length == 1 && Char.IsAsciiLetterOrDigit(last[0]) ? last
            : null;
        if (key == null)
            return null;
        parts.Add(key);
        var combo = String.Join('+', parts);
        return ScreenSteps.Combo(combo, mac: true) == null ? null : combo;
    }

    /// <summary><paramref name="text"/> is the phrase, maybe with a count after it ("scroll down 3"): the count, or 1.</summary>
    static int? Counted(string text, string phrase)
    {
        if (text == phrase)
            return 1;
        if (!text.StartsWith(phrase + " ", StringComparison.Ordinal))
            return null;
        var rest = text[(phrase.Length + 1)..];
        return Int32.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>What's named after one of the phrases' starts ("open" and the app), or null.</summary>
    static string? After(string text, string starts)
    {
        var start = Alternatives(starts)
            .OrderByDescending(s => s.Length)
            .FirstOrDefault(s => text.StartsWith(s + " ", StringComparison.Ordinal) && text.Length > s.Length + 1);
        return start == null ? null : text[(start.Length + 1)..].Trim();
    }

    /// <summary>The words as the person wrote them, for a name (an app is opened by its own spelling).</summary>
    static string Original(string said, string plain)
    {
        var trimmed = said.Trim().TrimEnd('.', '!', '?', '。');
        var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var count = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return words.Length >= count ? String.Join(' ', words[^count..]) : plain;
    }

    static IEnumerable<string> Alternatives(string phrases) => phrases.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Plain);

    /// <summary>A line of <c>word=meaning</c> pairs between <c>|</c>, by the plain word.</summary>
    static Dictionary<string, string> Pairs(string line) => line.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries))
        .Where(p => p.Length == 2)
        .GroupBy(p => Plain(p[0]))
        .ToDictionary(g => g.Key, g => g.First()[1]);

    /// <summary>Lower case, without accents, the punctuation round words, or doubled spaces.</summary>
    internal static string Plain(string? text)
    {
        if (String.IsNullOrWhiteSpace(text))
            return "";
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            plain.Append(c is ',' or '.' or '\'' or '!' or '?' or '¡' or '¿' or ';' or ':' or '"' or '“' or '”' or '\u2019' ? ' ' : c);
        return String.Join(' ', plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
