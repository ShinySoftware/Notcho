using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Notcho.Services;

/// <summary>The headings of a meeting's Markdown document, in the person's language.</summary>
public sealed record MinutesHeadings(string Date, string Length, string Summary, string ActionItems, string Transcript);

/// <summary>What the AI service wrote from a meeting's transcript, read from its answer.</summary>
/// <param name="Title">A short title for the meeting; null when it gave none.</param>
public sealed record MinutesWriting(string? Title, string? Summary, IReadOnlyList<string> Actions);

/// <summary>
/// Everything a meeting is turned into as text, with no UI and no services, so it's tested: times, the transcript, the
/// prompt for the AI service and the reading of its answer, and the Markdown document.
/// </summary>
public static class MinutesText
{
    /// <summary>Most of a transcript the AI service is sent (characters): about 50,000 tokens, which every service takes.</summary>
    public const int MaxPromptTranscript = 200_000;

    /// <summary>The answer's headings, as the prompt asks for them.</summary>
    const string TitleHeading = "TITLE";
    const string SummaryHeading = "SUMMARY";
    const string ActionsHeading = "ACTION ITEMS";

    /// <summary>What a model writes instead of an action item when there are none.</summary>
    static readonly HashSet<string> NoActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "none", "n/a", "na", "nothing", "no action items", "no action items.", "none.", "-", "no actions", "none identified", "none identified."
    };

    /// <summary>"4:05", "1:02:03": hours only when there are any (or <paramref name="hours"/> says to, for a list that has some).</summary>
    public static string Time(double seconds, bool hours = false)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return hours || t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    /// <summary>The transcript as paragraphs of about <paramref name="every"/> seconds, each starting with its time.</summary>
    public static string Transcript(IReadOnlyList<MinutesLine> lines, double every = 60)
    {
        var hours = lines.Count > 0 && lines[^1].Start >= 3600;
        var builder = new StringBuilder();
        double? paragraphStart = null;
        foreach (var line in lines.Where(l => !String.IsNullOrWhiteSpace(l.Text)))
        {
            if (paragraphStart is not { } start || line.Start - start >= every)
            {
                if (paragraphStart != null)
                    builder.Append("\n\n");
                paragraphStart = line.Start;
                builder.Append('[').Append(Time(line.Start, hours)).Append("] ");
            }
            else
            {
                builder.Append(' ');
            }
            builder.Append(line.Text.Trim());
        }
        return builder.ToString();
    }

    /// <summary>The transcript as it's sent to the AI service: a line each 30 seconds or so with its time, cut short past <see cref="MaxPromptTranscript"/>.</summary>
    public static string PromptTranscript(IReadOnlyList<MinutesLine> lines)
    {
        var text = Transcript(lines, 30).Replace("\n\n", "\n");
        return text.Length <= MaxPromptTranscript ? text : text[..MaxPromptTranscript];
    }

    /// <summary>
    /// What the AI service is asked for: a title, a summary and the action items, under fixed headings in a fixed order
    /// (in English, whatever language the meeting was in, so they can be found), the rest in the meeting's language.
    /// </summary>
    public static string Prompt(MinutesMeeting meeting)
    {
        var language = meeting.Language is { Length: > 0 } code && code != "auto" ? $" (language code \"{code}\")" : "";
        return $"""
            You are taking the minutes of a meeting. Below is its transcript, with the time each part starts. It was recorded from one microphone and the computer's sound together, so speakers aren't named; work out who said what only where the transcript makes it clear.
            The meeting is {Time(meeting.Duration)} long.

            Write, in the same language as the transcript{language}:
            - a short title for the meeting, at most 8 words;
            - a summary: what was discussed and what was decided, in 1 to 4 short paragraphs of plain text;
            - the action items: each thing someone agreed to do, one per line, starting with who will do it when that's clear ("Sam: send the budget by Friday"). If there are none, write "None".

            Answer in exactly this form, with these three headings in English and in capitals, and nothing before or after:

            {TitleHeading}: <the title>

            {SummaryHeading}:
            <the summary>

            {ActionsHeading}:
            - <an action item>
            - <another action item>

            Transcript:
            {PromptTranscript(meeting.Lines)}
            """;
    }

    /// <summary>
    /// What the model wrote, from its answer: the three headings found wherever they are and however they're dressed
    /// (Markdown headings, bold, a colon or not, the title on its heading's line or the next), the action items one a line
    /// with any bullet, number or check box taken off and "None" left out. A JSON object with the same parts is read too,
    /// for a model that answers in JSON whatever it's asked. Null when neither a summary nor action items can be found.
    /// </summary>
    public static MinutesWriting? ReadAnswer(string? answer)
    {
        if (String.IsNullOrWhiteSpace(answer))
            return null;
        return ReadSections(answer) ?? ReadJson(answer);
    }

    enum Part
    {
        None,
        Title,
        Summary,
        Actions
    }

    static MinutesWriting? ReadSections(string answer)
    {
        string? title = null;
        var summary = new List<string>();
        var actions = new List<string>();
        var part = Part.None;
        var found = false;
        foreach (var raw in answer.Replace("\r\n", "\n").Split('\n').Where(line => !line.TrimStart().StartsWith("```", StringComparison.Ordinal)))
        {
            var heading = Heading(raw, out var rest);
            if (heading != Part.None)
            {
                part = heading;
                found = true;
                if (rest.Length > 0)
                    AddTo(part, rest, ref title, summary, actions);
            }
            else
            {
                AddTo(part, raw, ref title, summary, actions);
            }
        }
        if (!found)
            return null;
        var text = String.Join('\n', summary).Trim();
        // Paragraphs kept, but never more than one blank line between them.
        while (text.Contains("\n\n\n", StringComparison.Ordinal))
            text = text.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        var kept = actions.Where(a => !NoActions.Contains(a)).Distinct(StringComparer.Ordinal).ToList();
        if (text.Length == 0 && kept.Count == 0)
            return null;
        return new MinutesWriting(title, text.Length > 0 ? text : null, kept);
    }

    static void AddTo(Part part, string line, ref string? title, List<string> summary, List<string> actions)
    {
        switch (part)
        {
            case Part.Title when title == null && Clean(line) is { Length: > 0 } t:
                title = t.Trim('"', '“', '”');
                break;
            case Part.Summary:
                summary.Add(line.Trim());
                break;
            case Part.Actions when Item(line) is { Length: > 0 } item:
                actions.Add(item);
                break;
        }
    }

    /// <summary>
    /// The heading a line is ("## Summary", "**ACTION ITEMS:**", "Title: Weekly sync"), and what follows it on the line;
    /// <see cref="Part.None"/> for any other line. A line only counts as a heading when the heading is all of it, or ends
    /// at a colon: "Summary of the budget" is the summary's own text.
    /// </summary>
    static Part Heading(string line, out string rest)
    {
        rest = "";
        var text = line.Trim().TrimStart('#', ' ', '\t', '>');
        var colon = text.IndexOf(':');
        var name = colon >= 0 ? text[..colon] : text;
        var part = PartNamed(Clean(name));
        if (part == Part.None)
            return Part.None;
        rest = colon >= 0 ? Clean(text[(colon + 1)..]) : "";
        return part;
    }

    static Part PartNamed(string name) => name.ToUpperInvariant() switch
    {
        "TITLE" or "MEETING TITLE" => Part.Title,
        "SUMMARY" or "MEETING SUMMARY" or "OVERVIEW" => Part.Summary,
        "ACTION ITEMS" or "ACTION ITEM" or "ACTIONS" or "ACTION POINTS" or "NEXT STEPS" or "TO DO" or "TO-DO" or "TODO" or "TASKS" => Part.Actions,
        _ => Part.None
    };

    /// <summary>A line without Markdown's emphasis round it, or spaces.</summary>
    static string Clean(string text) => text.Trim().Trim('*', '_', ' ', '\t', ':').Trim();

    /// <summary>An action item's text without its bullet, number or check box; empty for a line with nothing else.</summary>
    static string Item(string line)
    {
        var text = line.Trim();
        var stripped = true;
        while (stripped && text.Length > 0)
        {
            var before = text;
            text = text.TrimStart('-', '*', '•', '–', '—', '+', ' ', '\t');
            if (text.StartsWith("[ ]", StringComparison.Ordinal) || text.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
                text = text[3..];
            var digits = 0;
            while (digits < text.Length && Char.IsDigit(text[digits]))
                digits++;
            if (digits > 0 && digits < text.Length && text[digits] is '.' or ')')
                text = text[(digits + 1)..];
            text = text.Trim();
            stripped = text != before;
        }
        return Clean(text);
    }

    static MinutesWriting? ReadJson(string answer)
    {
        var first = answer.IndexOf('{');
        var last = answer.LastIndexOf('}');
        if (first < 0 || last <= first)
            return null;
        try
        {
            using var document = JsonDocument.Parse(answer[first..(last + 1)], new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            var title = Text(root, "title");
            var summary = Text(root, "summary");
            var actions = new[] { "actionItems", "action_items", "actions", "tasks" }
                .Select(name => Strings(root, name))
                .FirstOrDefault(list => list.Count > 0) ?? [];
            var kept = actions.Select(Item).Where(a => a.Length > 0 && !NoActions.Contains(a)).ToList();
            if (summary == null && kept.Count == 0)
                return null;
            return new MinutesWriting(title, summary, kept);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string? Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text.Trim() : null;

    static IReadOnlyList<string> Strings(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!.Trim()).Where(v => v.Length > 0).ToList()
            : [];

    /// <summary>The whole meeting as one Markdown document: its summary, its action items as check boxes, then the transcript.</summary>
    public static string Markdown(MinutesMeeting meeting, MinutesHeadings headings)
    {
        var builder = new StringBuilder();
        builder.Append("# ").Append(meeting.Name).Append("\n\n");
        builder.Append("- ").Append(headings.Date).Append(": ").Append(meeting.Started.LocalDateTime.ToString("f", CultureInfo.CurrentCulture)).Append('\n');
        if (meeting.Duration > 0)
            builder.Append("- ").Append(headings.Length).Append(": ").Append(Time(meeting.Duration)).Append('\n');
        builder.Append('\n');
        if (!String.IsNullOrWhiteSpace(meeting.Summary))
            builder.Append("## ").Append(headings.Summary).Append("\n\n").Append(meeting.Summary.Trim()).Append("\n\n");
        if (meeting.Actions.Count > 0)
        {
            builder.Append("## ").Append(headings.ActionItems).Append("\n\n");
            foreach (var action in meeting.Actions)
                builder.Append("- [ ] ").Append(action.Text).Append('\n');
            builder.Append('\n');
        }
        if (meeting.Lines.Count > 0)
            builder.Append("## ").Append(headings.Transcript).Append("\n\n").Append(Transcript(meeting.Lines)).Append("\n\n");
        return builder.ToString().TrimEnd() + "\n";
    }

    /// <summary>A name safe to save a file as on every system, from the meeting's name.</summary>
    public static string FileName(string name)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']));
        var safe = new string(name.Select(c => invalid.Contains(c) || Char.IsControl(c) ? '-' : c).ToArray()).Trim(' ', '.', '-');
        if (safe.Length > 100)
            safe = safe[..100].TrimEnd(' ', '.', '-');
        return safe.Length == 0 ? "Meeting" : safe;
    }
}
