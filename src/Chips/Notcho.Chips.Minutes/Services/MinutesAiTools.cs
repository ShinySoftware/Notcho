using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;
using static Notcho.Chips.AiToolKit;

namespace Notcho.Services;

/// <summary>
/// The Assistant's tools for Meeting minutes: finding past meetings and reading one, its summary, action items and
/// transcript. Only reading: a recording is started by the person's own press alone (the tab's button, the deck key, the
/// shortcut), so no tool starts, stops or changes one. What they answer is JSON built from nodes.
/// </summary>
/// <remarks>Registered by <c>chip.AiTools</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
sealed class MinutesAiTools(MinutesService minutes, TimeProvider time, MinutesAiToolsLocalized l) : IAiToolSource
{
    /// <summary>Most meetings a search answers with: the newest first, and how many more there were.</summary>
    internal const int MostFound = 20;

    /// <summary>Most of a summary a search gives each meeting; <c>minutes_get</c> gives it whole.</summary>
    internal const int MostSummary = 600;

    /// <summary>Most of a transcript <c>minutes_get</c> gives, in characters: about an hour's talk, without filling the model's context.</summary>
    internal const int MostTranscript = 40_000;

    public string Id => "minutes";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "person.2.wave.2.fill";
    public Color Tint => Ui.Red;
    public bool IsAvailable => minutes.IsSupported;
    public string? Unavailable => minutes.Unsupported;
    public bool HasWriteTools => false;

    public string? Instructions =>
        "You can find the user's recorded meetings with minutes_search and read one with minutes_get. Dates are yyyy-MM-dd " +
        "and times HH:mm in the user's local time. You can't start or stop a recording: only the user can, from the " +
        "Minutes tab, its deck key or its shortcut.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("minutes_search", l.MinutesSearchTool, l.MinutesSearchToolAbout, Writes: false),
        new("minutes_get", l.MinutesGetTool, l.MinutesGetToolAbout, Writes: false)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return Tool("minutes_search",
            "Lists the user's recorded meetings, newest first, with each one's id, title, date, length, summary and action items. " +
            "The query matches the title, summary, action items and transcript.",
            """{"type":"object","properties":{"query":{"type":"string","description":"Words to look for"},"from":{"type":"string","description":"yyyy-MM-dd, the first day"},"to":{"type":"string","description":"yyyy-MM-dd, the last day"}}}""",
            (args, _) => Task.FromResult(this.Search(Text(args, "query"), Day(args, "from"), Day(args, "to"))));
        yield return Tool("minutes_get",
            "Reads one recorded meeting by its id, from minutes_search: its summary, action items and transcript with times.",
            """{"type":"object","properties":{"id":{"type":"string"}},"required":["id"]}""",
            (args, _) => Task.FromResult(this.Get(Text(args, "id"))));
    }

    DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).DateTime;

    internal string Search(string? query, DateOnly? from, DateOnly? to)
    {
        var found = minutes.Meetings
            .Where(m => m.State != MinutesState.Recording)
            .Where(m => from == null || DateOnly.FromDateTime(this.Local(m.Started)) >= from)
            .Where(m => to == null || DateOnly.FromDateTime(this.Local(m.Started)) <= to)
            .Where(m => query == null || Matches(m, query))
            .OrderByDescending(m => m.Started)
            .ToList();
        var meetings = new JsonArray();
        foreach (var meeting in found.Take(MostFound))
        {
            var item = this.Heading(meeting);
            if (meeting.Summary is { } summary && summary.Trim().Length > 0)
                item["summary"] = Cut(summary.Trim(), MostSummary);
            if (meeting.Actions.Count > 0)
                item["action_items"] = Actions(meeting);
            meetings.Add((JsonNode)item);
        }
        var answer = new JsonObject { ["meetings"] = meetings };
        if (found.Count > MostFound)
            answer["more"] = found.Count - MostFound;
        return answer.ToJsonString();
    }

    internal string Get(string? id)
    {
        if (id == null || minutes.Find(id) is not { State: not MinutesState.Recording } meeting)
            return "No recorded meeting has that id; minutes_search lists them.";
        var item = this.Heading(meeting);
        if (meeting.Summary is { } summary && summary.Trim().Length > 0)
            item["summary"] = summary.Trim();
        if (meeting.Actions.Count > 0)
            item["action_items"] = Actions(meeting);
        if (meeting.WriteProblem is { } problem)
            item["not_written"] = problem;
        if (meeting.Error is { } error)
            item["error"] = error;
        var transcript = Transcript(meeting);
        if (transcript.Length > 0)
        {
            item["transcript"] = Cut(transcript, MostTranscript);
            if (transcript.Length > MostTranscript)
                item["transcript_cut"] = $"The transcript is cut at about {MostTranscript} of its {transcript.Length} characters; the summary covers the whole meeting.";
        }
        return item.ToJsonString();
    }

    JsonObject Heading(MinutesMeeting meeting)
    {
        var item = new JsonObject
        {
            ["id"] = meeting.Id,
            ["title"] = meeting.Name,
            ["date"] = this.Local(meeting.Started).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ["minutes"] = (int)Math.Round(meeting.Duration / 60)
        };
        if (meeting.State != MinutesState.Done)
            item["state"] = meeting.State.ToString().ToLowerInvariant();
        return item;
    }

    static JsonArray Actions(MinutesMeeting meeting)
        => new(meeting.Actions.Select(a => (JsonNode)new JsonObject { ["text"] = a.Text, ["on_tasks"] = a.AddedToTasks }).ToArray());

    /// <summary>The transcript a line a stretch, each with where it is in the meeting: <c>[12:30] What was said.</c></summary>
    static string Transcript(MinutesMeeting meeting)
    {
        var text = new StringBuilder();
        foreach (var line in meeting.Lines.Where(l => l.Text.Trim().Length > 0))
            text.Append('[').Append(MinutesText.Time(line.Start)).Append("] ").AppendLine(line.Text.Trim());
        return text.ToString().TrimEnd();
    }

    static bool Matches(MinutesMeeting meeting, string query)
        => Has(meeting.Name, query)
            || Has(meeting.Summary, query)
            || meeting.Actions.Any(a => Has(a.Text, query))
            || meeting.Lines.Any(line => Has(line.Text, query));

    static bool Has(string? text, string query) => text != null && text.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}
