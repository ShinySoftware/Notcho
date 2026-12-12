using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// A piece of text the person keeps to paste again (a signature, an address, a reply they give often), with a name to
/// find it by and, optionally, an abbreviation that text expansion swaps for it as it's typed.
/// </summary>
/// <param name="Id">Never changes: deck keys find the snippet by it, whatever it's renamed to.</param>
/// <param name="Text">What's pasted, with any placeholders (see <see cref="SnippetText"/>) still in it.</param>
/// <param name="Abbreviation">Typed to expand it (";sig"), or empty for none.</param>
public sealed record Snippet(string Id, string Name, string Text, string Abbreviation)
{
    /// <summary>The longest abbreviation: what's typed is only followed this far back (see <see cref="TypingBuffer.Capacity"/>).</summary>
    public const int MaxAbbreviation = 24;

    /// <summary>A new snippet, with an id of its own.</summary>
    public static Snippet New(string name, string text = "", string abbreviation = "")
        => new(Guid.NewGuid().ToString("N")[..12], name, text, CleanAbbreviation(abbreviation));

    /// <summary>
    /// An abbreviation as it's kept: no spaces, tabs or new lines (a space ends one), and no longer than
    /// <see cref="MaxAbbreviation"/>.
    /// </summary>
    public static string CleanAbbreviation(string abbreviation)
    {
        var kept = new string(abbreviation.Where(c => !Char.IsWhiteSpace(c) && !Char.IsControl(c)).ToArray());
        return kept.Length > MaxAbbreviation ? kept[..MaxAbbreviation] : kept;
    }

    /// <summary>The name shown: its own, or the start of its text when it has none.</summary>
    public string Title => this.Name.Trim().Length > 0 ? this.Name.Trim() : SnippetText.Preview(this.Text, 40);

    /// <summary>As stored: a small JSON object, so any text (new lines, bars, quotes) survives the trip.</summary>
    public string Format() => new JsonObject
    {
        ["id"] = this.Id,
        ["name"] = this.Name,
        ["text"] = this.Text,
        ["abbr"] = this.Abbreviation
    }.ToJsonString();

    /// <summary>A stored snippet, or null when it can't be read (it's left out rather than breaking the rest).</summary>
    public static Snippet? Parse(string stored)
    {
        try
        {
            var node = JsonNode.Parse(stored);
            if (node is not JsonObject o || o["id"]?.GetValue<string>() is not { Length: > 0 } id)
                return null;
            return new Snippet(id, o["name"]?.GetValue<string>() ?? "", o["text"]?.GetValue<string>() ?? "", CleanAbbreviation(o["abbr"]?.GetValue<string>() ?? ""));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>A snippet's text as it goes in, and how far back from its end the caret is to be put.</summary>
/// <param name="CaretBack">How many characters (as a left arrow moves) from the end the caret goes; 0 leaves it at the end.</param>
public readonly record struct SnippetExpansion(string Text, int CaretBack);

/// <summary>
/// The placeholders a snippet's text can hold, filled in as it's pasted: <c>{date}</c> and <c>{time}</c> (in the
/// language's short form, or a .NET format after a colon: <c>{date:yyyy-MM-dd}</c>), <c>{clipboard}</c> (the text on the
/// clipboard) and <c>{cursor}</c> (where the caret ends up; only the first counts). Anything else in braces is left as it
/// is, so text with braces of its own (code) pastes unchanged.
/// </summary>
public static class SnippetText
{
    /// <summary>Fills in the placeholders.</summary>
    /// <param name="clipboard">The text on the clipboard now, or null when there's none (an image).</param>
    public static SnippetExpansion Expand(string text, DateTimeOffset now, CultureInfo culture, string? clipboard)
    {
        var built = new StringBuilder(text.Length);
        int? cursor = null;
        var i = 0;
        while (i < text.Length)
        {
            var close = text[i] == '{' ? text.IndexOf('}', i + 1) : -1;
            var token = close > i ? text[(i + 1)..close] : null;
            var filled = token == null ? null : Fill(token, now, culture, clipboard);
            if (token != null && token.Equals("cursor", StringComparison.OrdinalIgnoreCase))
            {
                cursor ??= built.Length;
                i = close + 1;
            }
            else if (filled != null)
            {
                built.Append(filled);
                i = close + 1;
            }
            else
            {
                built.Append(text[i]);
                i++;
            }
        }
        var result = built.ToString();
        var back = cursor is { } at ? new StringInfo(result[at..]).LengthInTextElements : 0;
        return new SnippetExpansion(result, back);
    }

    /// <summary>A placeholder's text, or null when it isn't one (it's left as typed).</summary>
    static string? Fill(string token, DateTimeOffset now, CultureInfo culture, string? clipboard)
    {
        var colon = token.IndexOf(':');
        var name = (colon < 0 ? token : token[..colon]).Trim().ToLowerInvariant();
        var format = colon < 0 ? null : token[(colon + 1)..];
        try
        {
            return name switch
            {
                "date" => now.ToString(format is { Length: > 0 } ? format : "d", culture),
                "time" => now.ToString(format is { Length: > 0 } ? format : "t", culture),
                "clipboard" when colon < 0 => clipboard ?? "",
                _ => null
            };
        }
        catch (FormatException)
        {
            // A format .NET won't take: left as typed, so the mistake shows.
            return null;
        }
    }

    /// <summary>The start of a snippet's text on one line, for a list.</summary>
    public static string Preview(string text, int max = 80)
    {
        var line = String.Join(" ", text.Split((char[])['\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0));
        return line.Length > max ? line[..(max - 1)].TrimEnd() + "…" : line;
    }

    /// <summary>The snippet's text in the case its abbreviation was typed in (see <see cref="LetterCase"/>).</summary>
    public static string InCase(string text, LetterCase letterCase) => letterCase switch
    {
        LetterCase.Upper => text.ToUpper(CultureInfo.CurrentCulture),
        LetterCase.Capitalised when text.Length > 0 => Capitalise(text),
        _ => text
    };

    static string Capitalise(string text)
    {
        var at = text.ToList().FindIndex(Char.IsLetter);
        return at < 0 ? text : text[..at] + Char.ToUpper(text[at], CultureInfo.CurrentCulture) + text[(at + 1)..];
    }
}

/// <summary>When an abbreviation is swapped for its snippet.</summary>
public enum ExpansionTrigger
{
    /// <summary>Once it's followed by a space, a tab, a new line or punctuation: ";sig" alone in "a;signal" never goes.</summary>
    Delimiter,
    /// <summary>As soon as its last character is typed.</summary>
    Immediately
}

/// <summary>The case an abbreviation was typed in, for the snippet to follow it.</summary>
public enum LetterCase
{
    /// <summary>As the snippet is written.</summary>
    AsWritten,
    /// <summary>The abbreviation's first letter typed as a capital (";Sig"): so is the snippet's.</summary>
    Capitalised,
    /// <summary>The abbreviation typed in capitals (";SIG"): so is the snippet.</summary>
    Upper
}

/// <summary>
/// The last few characters typed, in memory only, for spotting an abbreviation as it's finished. Never more than
/// <see cref="Capacity"/>: older ones fall off the front. Never stored, logged or sent anywhere.
/// </summary>
public sealed class TypingBuffer
{
    public const int Capacity = 32;

    readonly StringBuilder typed = new(Capacity + 8);

    public string Text => this.typed.ToString();

    public void Add(string text)
    {
        this.typed.Append(text);
        if (this.typed.Length > Capacity)
            this.typed.Remove(0, this.typed.Length - Capacity);
    }

    /// <summary>The last character typed is gone (a surrogate pair as one).</summary>
    public void Backspace()
    {
        if (this.typed.Length == 0)
            return;
        var take = this.typed.Length > 1 && Char.IsLowSurrogate(this.typed[^1]) && Char.IsHighSurrogate(this.typed[^2]) ? 2 : 1;
        this.typed.Remove(this.typed.Length - take, take);
    }

    public void Reset() => this.typed.Clear();
}

/// <summary>An abbreviation just finished: the snippet, and what to do about what's on the screen.</summary>
/// <param name="Erase">How many characters to take back with backspaces: the abbreviation as it reached the app.</param>
/// <param name="After">What to type after the snippet: the delimiter that finished it (kept from the app), if it's one that stays.</param>
public sealed record ExpansionMatch(Snippet Snippet, int Erase, string After, LetterCase Case);

/// <summary>
/// Text expansion's reading of what's typed: each key fed in, the buffer kept, and the abbreviation it finishes, if any.
/// Pure, so it's tested without a keyboard. Fed on the tap's thread and changed on the main one, so it locks.
/// </summary>
/// <remarks>
/// The rules: abbreviations match without regard to case, the longest first, and one typed exactly as it's written beats
/// one that differs only in case. An abbreviation that starts with a letter or digit must start a word (";sig" may follow
/// anything, "sig" can't be the end of "design"). With <see cref="ExpansionTrigger.Delimiter"/>, a space, tab, new line
/// or punctuation finishes it; that key is kept from the app, and typed again after the snippet unless it was a tab or a
/// new line (which would send a message or leave the field). With <see cref="ExpansionTrigger.Immediately"/>, its last
/// character finishes it, and that character is kept from the app.
/// </remarks>
public sealed class TextExpander
{
    readonly object gate = new();
    readonly TypingBuffer buffer = new();
    IReadOnlyList<Snippet> snippets = [];
    ExpansionTrigger trigger;

    /// <summary>The snippets with abbreviations, and when they go. Forgets what was typed.</summary>
    public void Use(IEnumerable<Snippet> all, ExpansionTrigger when)
    {
        lock (this.gate)
        {
            this.snippets = all.Where(s => s.Abbreviation.Length > 0).ToList();
            this.trigger = when;
            this.buffer.Reset();
        }
    }

    /// <summary>Forgets what was typed.</summary>
    public void Reset()
    {
        lock (this.gate)
            this.buffer.Reset();
    }

    /// <summary>What's remembered now, for tests.</summary>
    internal string Typed
    {
        get
        {
            lock (this.gate)
                return this.buffer.Text;
        }
    }

    /// <summary>One key typed: the abbreviation it finished, or null. A match forgets what was typed.</summary>
    public ExpansionMatch? Feed(TypedKey key)
    {
        lock (this.gate)
        {
            switch (key.Kind)
            {
                case TypedKind.Backspace:
                    this.buffer.Backspace();
                    return null;
                case TypedKind.Reset:
                    this.buffer.Reset();
                    return null;
            }
            var match = this.snippets.Count == 0 ? null : this.Finish(key.Text);
            if (match != null)
                this.buffer.Reset();
            return match;
        }
    }

    ExpansionMatch? Finish(string text)
    {
        // A key that typed several characters at once (an input method's word) can't finish one cleanly.
        var single = text.Length == 1 || (text.Length == 2 && Char.IsSurrogatePair(text[0], text[1]));
        if (!single)
        {
            this.buffer.Add(text);
            return null;
        }

        if (this.trigger == ExpansionTrigger.Delimiter)
        {
            if (!IsDelimiter(text[0]))
            {
                this.buffer.Add(text);
                return null;
            }
            var found = Match(this.buffer.Text, this.snippets);
            this.buffer.Add(text);
            var after = text is "\n" or "\t" ? "" : text;
            return found is { } f ? new ExpansionMatch(f.Snippet, f.Typed.Length, after, CaseOf(f.Typed, f.Snippet.Abbreviation)) : null;
        }

        this.buffer.Add(text);
        var now = Match(this.buffer.Text, this.snippets);
        // The last character never reached the app.
        return now is { } n ? new ExpansionMatch(n.Snippet, n.Typed.Length - text.Length, "", CaseOf(n.Typed, n.Snippet.Abbreviation)) : null;
    }

    /// <summary>A key that ends a word: whitespace or punctuation (symbols such as ; and @ too).</summary>
    public static bool IsDelimiter(char c) => Char.IsWhiteSpace(c) || Char.IsPunctuation(c) || Char.IsSymbol(c);

    /// <summary>The abbreviation <paramref name="typed"/> ends with, the longest first, and the text it was typed as.</summary>
    public static (Snippet Snippet, string Typed)? Match(string typed, IReadOnlyList<Snippet> snippets)
    {
        var found = snippets
            .Where(s => s.Abbreviation.Length > 0 && typed.EndsWith(s.Abbreviation, StringComparison.OrdinalIgnoreCase) && StartsWord(typed, s.Abbreviation))
            .OrderByDescending(s => s.Abbreviation.Length)
            .ThenByDescending(s => typed.EndsWith(s.Abbreviation, StringComparison.Ordinal))
            .FirstOrDefault();
        return found == null ? null : (found, typed[^found.Abbreviation.Length..]);
    }

    /// <summary>An abbreviation starting with a letter or digit must start a word; one starting with punctuation may follow anything.</summary>
    static bool StartsWord(string typed, string abbreviation)
    {
        if (!Char.IsLetterOrDigit(abbreviation[0]) || typed.Length == abbreviation.Length)
            return true;
        return !Char.IsLetterOrDigit(typed[^(abbreviation.Length + 1)]);
    }

    /// <summary>The case the abbreviation was typed in, against how it's written.</summary>
    public static LetterCase CaseOf(string typed, string written)
    {
        if (typed == written)
            return LetterCase.AsWritten;
        var typedLetters = typed.Where(Char.IsLetter).ToList();
        var writtenLetters = written.Where(Char.IsLetter).ToList();
        if (typedLetters.Count == 0)
            return LetterCase.AsWritten;
        if (typedLetters.Count > 1 && typedLetters.All(Char.IsUpper) && !writtenLetters.All(Char.IsUpper))
            return LetterCase.Upper;
        return Char.IsUpper(typedLetters[0]) && Char.IsLower(writtenLetters[0]) ? LetterCase.Capitalised : LetterCase.AsWritten;
    }
}
