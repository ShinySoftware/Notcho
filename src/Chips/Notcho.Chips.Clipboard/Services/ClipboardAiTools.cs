using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Assistant's clipboard tools: reading the recent text clips always, and copying text only with writing allowed in
/// Settings ▸ Assistant. Only text is given, never a picture's bytes, each clip cut short. What a password manager marks
/// concealed or transient never reaches the history (each head's <c>IClipboardWatcher</c> leaves it out, as it does
/// Notcho's own generated passwords), so it can never reach the model either.
/// </summary>
sealed class ClipboardAiTools(ClipboardService clipboard, IDispatcher dispatcher, TimeProvider time, ClipboardAiToolsLocalized l) : IAiToolSource
{
    /// <summary>Clips given when the model doesn't say how many.</summary>
    internal const int DefaultCount = 10;

    /// <summary>The most clips one call gives: the history keeps fifty.</summary>
    internal const int MostCount = 50;

    /// <summary>The longest a clip is given: a long paste is cut there, and said to be.</summary>
    internal const int MostLength = 2000;

    public string Id => "clipboard";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "doc.on.clipboard";
    public Color Tint => Ui.Teal;
    public bool IsAvailable => true;
    public bool HasWriteTools => true;

    /// <summary>
    /// Off until switched on in Settings ▸ Assistant: what's copied is often private (a message, an address, a code), so
    /// the model sees it only once the person has chosen to let it.
    /// </summary>
    public bool OnByDefault => false;

    public string? Instructions =>
        "The clipboard history is private: use clipboard_history only when the user refers to something they copied, " +
        "and quote no more of it than they need. Times are the user's local time.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("clipboard_history", l.ClipboardHistoryTool, l.ClipboardHistoryToolAbout, Writes: false),
        new("clipboard_copy", l.ClipboardCopyTool, l.ClipboardCopyToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new HandMadeTool("clipboard_history",
            "Gives the user's recently copied text, newest first, with when each was copied. Pictures are left out.",
            """{"type":"object","properties":{"count":{"type":"integer","description":"How many clips, 1 to 50; 10 if not given"},"query":{"type":"string","description":"Only clips containing this text"}}}""",
            (args, _) => dispatcher.DispatchAsync(() => this.History(ToolArgs.Number(args, "count"), ToolArgs.Text(args, "query"))));
        if (!write)
            yield break;

        yield return new HandMadeTool("clipboard_copy",
            "Puts text on the user's clipboard, ready to paste, and into their clipboard history.",
            """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}""",
            (args, _) => dispatcher.DispatchAsync(() =>
            {
                if (ToolArgs.Text(args, "text") is { } text)
                {
                    clipboard.Copy(text);
                    return "Copied.";
                }
                return "There's no text to copy.";
            }));
    }

    string History(double? count, string? query)
    {
        var most = Math.Clamp((int)Math.Round(count ?? DefaultCount), 1, MostCount);
        var clips = clipboard.Items
            .Where(i => !i.IsImage)
            .Where(i => query == null || i.Text.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(i => i.Copied)
            .Take(most)
            .Select(this.Clip)
            .ToArray();
        return new JsonObject { ["clips"] = new JsonArray(clips) }.ToJsonString();
    }

    JsonNode Clip(ClipboardItem item)
    {
        var cut = item.Text.Length > MostLength;
        var clip = new JsonObject
        {
            ["text"] = cut ? item.Text[..MostLength] : item.Text,
            ["copied"] = TimeZoneInfo.ConvertTime(item.Copied, time.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ["kind"] = ClipboardHistory.Kind(item).ToString().ToLowerInvariant()
        };
        if (cut)
            clip["cut_from"] = item.Text.Length;
        if (item.Pinned)
            clip["pinned"] = true;
        if (item.From != null)
            clip["from"] = item.From;
        return clip;
    }
}
