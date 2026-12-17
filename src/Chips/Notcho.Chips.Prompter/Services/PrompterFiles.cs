namespace Notcho.Services;

/// <summary>Scripts from files: a slide deck's presenter notes, and script files opened and saved from Settings.</summary>
public static class PrompterFiles
{
    /// <summary>What a page break is written as, between slides' notes and wherever a script wants one.</summary>
    public const string PageBreak = "---";

    /// <summary>The kinds Open script… offers: plain text and Markdown.</summary>
    public static readonly IReadOnlyList<string> ScriptExtensions = ["txt", "md", "text"];

    /// <summary>The kinds Import notes from PowerPoint… offers, as the slide show opens them.</summary>
    public static readonly IReadOnlyList<string> DeckExtensions = ["pptx", "ppsx"];

    /// <summary>
    /// A script from a deck's notes: each slide's notes a page, in the order the show plays them, slides without notes
    /// left out. Empty when no slide has any.
    /// </summary>
    public static string FromNotes(IEnumerable<SlideNotes> slides)
    {
        var pages = slides
            .Select(s => s.Notes?.ReplaceLineEndings("\n").Trim())
            .Where(notes => !String.IsNullOrEmpty(notes))
            // A line of dashes in the notes themselves would start a page of its own.
            .Select(notes => String.Join('\n', notes!.Split('\n').Where(line => !ScriptFollower.IsPageBreak(line))));
        return String.Join($"\n{PageBreak}\n", pages);
    }

    /// <summary>A script file's text as the teleprompter keeps it: its line breaks as \n, and nothing past the length a phone may send.</summary>
    public static string FromFile(string text)
    {
        var script = text.ReplaceLineEndings("\n");
        return script.Length > Notcho.Deck.TeleprompterScript.MaxLength ? script[..Notcho.Deck.TeleprompterScript.MaxLength] : script;
    }
}
