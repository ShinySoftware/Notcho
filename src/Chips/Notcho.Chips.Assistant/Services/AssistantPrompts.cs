using System.Globalization;
using System.Text;

namespace Notcho.Services;

/// <summary>
/// A prompt the person saved in Settings ▸ Assistant, to put in the message box by typing a slash and its name rather than
/// typing it out again.
/// </summary>
/// <param name="Id">Made when it's added and never changed, so its form in Settings follows it through a rename.</param>
/// <param name="Name">What's typed after the slash: lower case letters, digits and dashes, unique among the prompts.</param>
/// <param name="Text">What it puts in the box, its placeholders (see <see cref="AssistantPromptRules.Placeholders"/>) filled in.</param>
public sealed record AssistantPrompt(string Id, string Name, string Text)
{
    /// <summary>As it's stored: the id and the name, which never hold a '|', then the text, which keeps any.</summary>
    public string Format() => String.Join('|', this.Id, this.Name, this.Text);

    /// <summary>A stored prompt; null for a line that isn't one.</summary>
    public static AssistantPrompt? Parse(string line)
    {
        var parts = line.Split('|', 3);
        if (parts.Length < 3 || parts[0].Length == 0 || parts[1].Length == 0)
            return null;
        return new AssistantPrompt(parts[0], parts[1], parts[2]);
    }
}

/// <summary>What a prompt's placeholders are filled with as it's put in the box: read just then, so they're current.</summary>
/// <param name="Clipboard">The text on the clipboard; null when there's none (or it couldn't be read).</param>
public sealed record AssistantPromptValues(DateTimeOffset Now, string? Clipboard);

/// <summary>
/// The rules for saved prompts and the person's own instructions, with nothing to show or store, so they're tested: how a
/// name is cleaned and kept unique, which prompts match what's typed after a slash, a message that's a prompt's name alone,
/// and the placeholders filled in.
/// </summary>
public static class AssistantPromptRules
{
    /// <summary>The placeholders a prompt's text may hold, each replaced as the prompt is used.</summary>
    public static readonly IReadOnlyList<string> Placeholders = ["{clipboard}", "{date}", "{time}"];

    /// <summary>The most prompts offered under the box at once.</summary>
    public const int MostOffered = 6;

    /// <summary>
    /// The person's own instructions as the system prompt they're added as, after the Assistant's own; null when there are
    /// none, so an empty box adds nothing.
    /// </summary>
    public static string? InstructionsPrompt(string? instructions)
    {
        var text = instructions?.Trim() ?? "";
        if (text.Length == 0)
            return null;
        return "The user has given you these instructions of their own. Follow them in every reply; where they differ from the guidance above, theirs win:\n" + text;
    }

    /// <summary>
    /// A name as it's kept: lower case, its spaces and underscores made dashes, a slash typed before it dropped, and anything
    /// else that isn't a letter or a digit left out, so it's one word to type after the slash.
    /// </summary>
    public static string CleanName(string typed)
    {
        var name = new StringBuilder();
        var kept = typed.Trim().TrimStart('/').ToLower(CultureInfo.InvariantCulture)
            .Where(c => Char.IsLetterOrDigit(c) || c is ' ' or '_' or '-')
            .Select(c => c is ' ' or '_' ? '-' : c);
        // One dash where several came together ("fix  grammar").
        foreach (var c in kept.Where(c => c != '-' || name.Length == 0 || name[^1] != '-'))
            name.Append(c);
        return name.ToString().Trim('-');
    }

    /// <summary>
    /// <paramref name="name"/> cleaned, or with a number after it (<c>summary-2</c>) when another prompt has it already; an
    /// empty one is <paramref name="fallback"/>.
    /// </summary>
    public static string UniqueName(string name, IEnumerable<string> others, string fallback = "prompt")
    {
        var clean = CleanName(name);
        if (clean.Length == 0)
            clean = fallback;
        var taken = others.ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(clean))
            return clean;
        var n = 2;
        while (taken.Contains($"{clean}-{n}"))
            n++;
        return $"{clean}-{n}";
    }

    /// <summary>
    /// What's typed after a slash at the start of the box while it's still a name being typed (no space or line yet);
    /// null when the box doesn't start with one.
    /// </summary>
    public static string? Typing(string? box)
    {
        if (box is not { Length: > 0 } text || text[0] != '/')
            return null;
        var typed = text[1..];
        return typed.Any(Char.IsWhiteSpace) ? null : typed.ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The prompts to offer for what's in the box: those whose name starts with what's typed after the slash (all of them
    /// for the slash alone), the one named exactly first, then by name; none when the box isn't a slash and a name.
    /// </summary>
    public static IReadOnlyList<AssistantPrompt> Matching(string? box, IEnumerable<AssistantPrompt> prompts)
    {
        if (Typing(box) is not { } typed)
            return [];
        return prompts
            .Where(p => p.Name.StartsWith(typed, StringComparison.Ordinal))
            .OrderBy(p => p.Name == typed ? 0 : 1)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .Take(MostOffered)
            .ToList();
    }

    /// <summary>
    /// The prompt a message sent as a slash and a prompt's name alone (<c>/summary</c>) stands for, so Return on it sends the
    /// prompt rather than the name; null for any other message.
    /// </summary>
    public static AssistantPrompt? Command(string? message, IEnumerable<AssistantPrompt> prompts)
    {
        var text = message?.Trim();
        if (Typing(text) is not { Length: > 0 } typed)
            return null;
        return prompts.FirstOrDefault(p => p.Name == typed);
    }

    /// <summary>
    /// A prompt's text with its placeholders filled in: the clipboard's text (nothing when it has none), today's date and the
    /// time now, written as the person's language writes them. Placeholders are matched in any case.
    /// </summary>
    public static string Expand(string text, AssistantPromptValues values, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return text
            .Replace("{clipboard}", values.Clipboard ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", values.Now.ToString("D", culture), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", values.Now.ToString("t", culture), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a prompt's text needs the clipboard read before it's filled in.</summary>
    public static bool NeedsClipboard(string text) => text.Contains("{clipboard}", StringComparison.OrdinalIgnoreCase);
}
