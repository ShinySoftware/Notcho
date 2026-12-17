using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Notcho.Services;

/// <summary>The headings of an episode's Markdown document, in the person's language.</summary>
public sealed record EpisodeHeadings(
    string Source,
    string Length,
    string Titles,
    string Description,
    string ShortDescription,
    string Chapters,
    string Tags,
    string Transcript);

/// <summary>What the AI service wrote from a transcript, read from its answer.</summary>
public sealed record EpisodeWriting(
    IReadOnlyList<string> Titles,
    string? Description,
    string? ShortDescription,
    IReadOnlyList<EpisodeChapter> Chapters,
    IReadOnlyList<string> Tags);

/// <summary>
/// Everything an episode is turned into as text, with no UI and no services, so it's tested: times, subtitles (SRT),
/// YouTube's chapter list, the transcript, the Markdown document, the links typed or pasted, and the prompt for the AI
/// service and the reading of its answer.
/// </summary>
public static class EpisodeText
{
    /// <summary>The kinds of file Episode takes: recordings and videos the system's decoders read (each computer some of them).</summary>
    public static readonly IReadOnlySet<string> MediaExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma", ".aiff", ".aif",
        ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v", ".wmv", ".mpeg", ".mpg"
    };

    /// <summary>YouTube's least gap between chapters.</summary>
    public const double MinChapterGap = 10;

    /// <summary>Most of a transcript the AI service is sent (characters): about 50,000 tokens, which every service takes.</summary>
    public const int MaxPromptTranscript = 200_000;

    public static bool IsMedia(string path) => MediaExtensions.Contains(Path.GetExtension(path));

    public static bool IsLink(string source) => source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>A download's extension from its content type ("audio/mpeg" is ".mp3"), for a link whose path doesn't say; null for anything else.</summary>
    public static string? ExtensionOf(string? mediaType) => mediaType?.ToLowerInvariant() switch
    {
        "audio/mpeg" or "audio/mp3" => ".mp3",
        "audio/mp4" or "audio/m4a" or "audio/x-m4a" => ".m4a",
        "audio/aac" or "audio/x-aac" => ".aac",
        "audio/wav" or "audio/x-wav" or "audio/wave" or "audio/vnd.wave" => ".wav",
        "audio/flac" or "audio/x-flac" => ".flac",
        "audio/ogg" => ".ogg",
        "audio/opus" => ".opus",
        "audio/aiff" or "audio/x-aiff" => ".aiff",
        "audio/x-ms-wma" => ".wma",
        "audio/webm" or "video/webm" => ".webm",
        "video/mp4" => ".mp4",
        "video/quicktime" => ".mov",
        "video/x-m4v" => ".m4v",
        "video/x-matroska" => ".mkv",
        "video/x-msvideo" => ".avi",
        "video/x-ms-wmv" => ".wmv",
        "video/mpeg" => ".mpg",
        _ => null
    };

    /// <summary>The web links in what was typed or pasted, one per word, in order and without repeats.</summary>
    public static IReadOnlyList<string> Links(string? text)
    {
        if (String.IsNullOrWhiteSpace(text))
            return [];
        return text
            .Split((char[])[' ', '\t', '\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.Trim('<', '>', '"', '\'', '(', ')'))
            .Where(w => Uri.TryCreate(w, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>"4:05", "1:02:03": hours only when there are any (or <paramref name="hours"/> says to, for a list that has some).</summary>
    public static string Time(double seconds, bool hours = false)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return hours || t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    /// <summary>"00:01:02,345", SRT's time.</summary>
    public static string SrtTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";
    }

    /// <summary>A time written as "1:02:03", "02:03" or "123" (seconds); null when it isn't one.</summary>
    public static double? ParseTime(string? text)
    {
        if (String.IsNullOrWhiteSpace(text))
            return null;
        var parts = text.Trim().Split(':');
        if (parts.Length > 3)
            return null;
        double total = 0;
        foreach (var part in parts)
        {
            if (!Double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
                return null;
            total = total * 60 + value;
        }
        return total;
    }

    /// <summary>The subtitles: one cue per line heard, at most two lines of about 42 characters each, as players like them.</summary>
    public static string Srt(IReadOnlyList<EpisodeLine> lines)
    {
        var builder = new StringBuilder();
        var number = 0;
        foreach (var line in lines.Where(l => !String.IsNullOrWhiteSpace(l.Text)))
        {
            number++;
            builder.Append(number.ToString(CultureInfo.InvariantCulture)).Append('\n');
            builder.Append(SrtTime(line.Start)).Append(" --> ").Append(SrtTime(Math.Max(line.End, line.Start + 0.5))).Append('\n');
            builder.Append(Wrap(line.Text.Trim(), 42)).Append("\n\n");
        }
        return builder.ToString();
    }

    /// <summary>Text broken into lines of about <paramref name="width"/> characters, at spaces.</summary>
    static string Wrap(string text, int width)
    {
        if (text.Length <= width)
            return text;
        var builder = new StringBuilder();
        var lineLength = 0;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (lineLength > 0 && lineLength + 1 + word.Length > width)
            {
                builder.Append('\n');
                lineLength = 0;
            }
            else if (lineLength > 0)
            {
                builder.Append(' ');
                lineLength++;
            }
            builder.Append(word);
            lineLength += word.Length;
        }
        return builder.ToString();
    }

    /// <summary>YouTube's chapter list, as it's pasted into a description: "00:00 Welcome", a line each.</summary>
    public static string ChapterList(IReadOnlyList<EpisodeChapter> chapters)
    {
        var hours = chapters.Any(c => c.Start >= 3600);
        return String.Join('\n', chapters.Select(c => $"{Time(c.Start, hours)} {c.Title}"));
    }

    /// <summary>
    /// Chapters as YouTube takes them: in order, the first at 0:00, each at least <see cref="MinChapterGap"/> seconds
    /// after the one before, none past the end, and none untitled. What the model gives is made to fit, not refused.
    /// </summary>
    public static IReadOnlyList<EpisodeChapter> FitChapters(IEnumerable<EpisodeChapter> chapters, double duration)
    {
        var kept = new List<EpisodeChapter>();
        var ordered = chapters
            .Where(c => !String.IsNullOrWhiteSpace(c.Title) && c.Start >= 0 && (duration <= 0 || c.Start < duration))
            .OrderBy(c => c.Start);
        foreach (var chapter in ordered)
        {
            var start = kept.Count == 0 ? 0 : Math.Floor(chapter.Start);
            if (kept.Count == 0 || start - kept[^1].Start >= MinChapterGap)
                kept.Add(new EpisodeChapter(start, chapter.Title.Trim()));
        }
        return kept;
    }

    /// <summary>The transcript as paragraphs of about <paramref name="every"/> seconds, each starting with its time.</summary>
    public static string Transcript(IReadOnlyList<EpisodeLine> lines, double every = 60)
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
    public static string PromptTranscript(IReadOnlyList<EpisodeLine> lines)
    {
        var text = Transcript(lines, 30).Replace("\n\n", "\n");
        return text.Length <= MaxPromptTranscript ? text : text[..MaxPromptTranscript];
    }

    /// <summary>What the AI service is asked for: the whole job, and the answer's shape, in one message.</summary>
    public static string Prompt(EpisodeItem item)
    {
        var language = item.Language is { Length: > 0 } code && code != "auto" ? $" (language code \"{code}\")" : "";
        return $$"""
            You are helping a creator publish an episode (a video or podcast) on YouTube. Below is its transcript, with the time each part starts.
            The episode is called "{{item.Name}}" and is {{Time(item.Duration)}} long.

            Write, in the same language as the transcript{{language}}:
            - "titles": 5 different titles, each under 70 characters, engaging and accurate, no clickbait, no quotes around them.
            - "description": a description for YouTube of about 150 words: what the episode covers and why to watch. Plain text, short paragraphs, no hashtags, no chapter list.
            - "shortDescription": about 50 words, for a social post or a podcast feed.
            - "chapters": chapters for YouTube, about one every 5 to 10 minutes (at least 3 when the episode is over 3 minutes long), the first at "00:00". Each has "start" (the time it starts, as in the transcript, "MM:SS" or "H:MM:SS") and "title" (at most 8 words). Put them where the topic really changes.
            - "tags": 10 to 15 search tags, lower case.

            Answer with only a JSON object with exactly those keys, and nothing before or after it.

            Transcript:
            {{PromptTranscript(item.Lines)}}
            """;
    }

    /// <summary>
    /// What the model wrote, from its answer: the JSON object in it (fenced or not, with words around it or not). Null
    /// when there's no object to read; a missing part is simply left out.
    /// </summary>
    public static EpisodeWriting? ReadAnswer(string? answer, double duration)
    {
        if (String.IsNullOrWhiteSpace(answer))
            return null;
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

            var chapters = new List<EpisodeChapter>();
            if (root.TryGetProperty("chapters", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var chapter in list.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object))
                {
                    var start = chapter.TryGetProperty("start", out var s) ? (s.ValueKind == JsonValueKind.Number ? s.GetDouble() : ParseTime(s.ToString())) : null;
                    var title = chapter.TryGetProperty("title", out var t) ? t.ToString() : null;
                    if (start is { } at && !String.IsNullOrWhiteSpace(title))
                        chapters.Add(new EpisodeChapter(at, title));
                }
            }

            return new EpisodeWriting(
                Strings(root, "titles"),
                Text(root, "description"),
                Text(root, "shortDescription"),
                FitChapters(chapters, duration),
                Strings(root, "tags"));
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

    /// <summary>The whole episode as one Markdown document: what was written, then the transcript.</summary>
    public static string Markdown(EpisodeItem item, EpisodeHeadings headings)
    {
        var builder = new StringBuilder();
        builder.Append("# ").Append(item.Name).Append("\n\n");
        builder.Append("- ").Append(headings.Source).Append(": ").Append(item.Source).Append('\n');
        if (item.Duration > 0)
            builder.Append("- ").Append(headings.Length).Append(": ").Append(Time(item.Duration)).Append('\n');
        builder.Append('\n');

        if (item.Titles.Count > 0)
        {
            builder.Append("## ").Append(headings.Titles).Append("\n\n");
            for (var i = 0; i < item.Titles.Count; i++)
                builder.Append(i + 1).Append(". ").Append(item.Titles[i]).Append('\n');
            builder.Append('\n');
        }
        Section(builder, headings.Description, item.Description);
        Section(builder, headings.ShortDescription, item.ShortDescription);
        if (item.Chapters.Count > 0)
            Section(builder, headings.Chapters, "```\n" + ChapterList(item.Chapters) + "\n```");
        if (item.Tags.Count > 0)
            Section(builder, headings.Tags, String.Join(", ", item.Tags));
        Section(builder, headings.Transcript, Transcript(item.Lines));
        return builder.ToString().TrimEnd() + "\n";
    }

    static void Section(StringBuilder builder, string heading, string? body)
    {
        if (String.IsNullOrWhiteSpace(body))
            return;
        builder.Append("## ").Append(heading).Append("\n\n").Append(body.Trim()).Append("\n\n");
    }

    /// <summary>A name safe to save a file as on every system, from the episode's name.</summary>
    public static string FileName(string name)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']));
        var safe = new string(name.Select(c => invalid.Contains(c) || Char.IsControl(c) ? '-' : c).ToArray()).Trim(' ', '.', '-');
        if (safe.Length > 100)
            safe = safe[..100].TrimEnd(' ', '.', '-');
        return safe.Length == 0 ? "Episode" : safe;
    }
}
