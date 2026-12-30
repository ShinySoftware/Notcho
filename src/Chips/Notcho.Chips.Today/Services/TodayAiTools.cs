using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;
using static Notcho.Chips.AiToolKit;

namespace Notcho.Services;

/// <summary>
/// The Assistant's tools for Today: what the day holds, as Today's plan lays it out from every chip that offers part of it,
/// and the day's wrap-up as the chips gather it (what got done, the meetings, what's still open). Only reading, and knowing
/// no chip: what's there is whatever the sources say. What they answer is JSON built from nodes.
/// </summary>
/// <remarks>Registered by <c>chip.AiTools</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
sealed class TodayAiTools(TodayService today, TodayWrapUp wrapUp, IDispatcher dispatcher, TimeProvider time, TodayAiToolsLocalized l) : IAiToolSource
{
    /// <summary>Most of a meeting's summary the wrap-up gives the model, as the wrap-up's own writing is given.</summary>
    const int MostDetail = DayWrapUp.MostDetail;

    public string Id => "today";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "sun.horizon.fill";
    public Color Tint => Ui.Orange;
    public bool IsAvailable => true;
    public bool HasWriteTools => false;

    public string? Instructions =>
        "today_overview gives the user's day as the Today tab shows it: what's wrong, what's running, the events and tasks by " +
        "time, what's to do, tomorrow, markets and headlines, with the weather. today_wrapup gathers what got done today, " +
        "the meetings and what's still open; write any recap yourself from it. Days are yyyy-MM-dd and times HH:mm, local.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("today_overview", l.TodayOverviewTool, l.TodayOverviewToolAbout, Writes: false),
        new("today_wrapup", l.TodayWrapupTool, l.TodayWrapupToolAbout, Writes: false)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return Tool("today_overview",
            "Gives what the user's day holds, as the Today tab lays it out: glances (the weather), alerts, running, all_day, " +
            "timeline (with now_after: how many of it have started), to_do, tomorrow, markets and headlines. " +
            "Only today and tomorrow are known.",
            """{"type":"object","properties":{"day":{"type":"string","description":"today (the default), tomorrow, or yyyy-MM-dd"}}}""",
            (args, ct) => dispatcher.DispatchAsync(() => this.OverviewAsync(Text(args, "day"), ct)));
        yield return Tool("today_wrapup",
            "Gathers the user's day so far from the chips that have something to say about it: done (tasks checked off), " +
            "meetings (with their minutes' summaries) and open (still to do, due today or overdue). Items, not a summary.",
            """{"type":"object","properties":{}}""",
            (_, ct) => dispatcher.DispatchAsync(() => this.WrapUpAsync(ct)));
    }

    DateTime Now => time.GetLocalNow().DateTime;

    internal async Task<string> OverviewAsync(string? asked, CancellationToken ct)
    {
        var date = DateOnly.FromDateTime(this.Now);
        DateOnly? day = asked?.ToLowerInvariant() switch
        {
            null or "today" => date,
            "tomorrow" => date.AddDays(1),
            _ => DateOnly.TryParseExact(asked, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null
        };
        if (day == null)
            return "The day is today, tomorrow or yyyy-MM-dd.";
        if (day != date && day != date.AddDays(1))
            return "Today only knows today and tomorrow.";

        // What's gone stale is fetched first, as when the tab opens; each source keeps to its own schedule.
        await today.RefreshAsync(ct).ConfigureAwait(true);
        var plan = today.Plan();
        var answer = new JsonObject
        {
            ["date"] = Day(day.Value),
            ["now"] = this.Now.ToString("HH:mm", CultureInfo.InvariantCulture)
        };
        if (day != date)
        {
            answer["tomorrow"] = Entries(plan.Tomorrow);
            return answer.ToJsonString();
        }
        if (plan.Glances.Count > 0)
            answer["glances"] = new JsonArray(plan.Glances.Select(Glance).ToArray());
        Add(answer, "alerts", plan.Alerts);
        Add(answer, "running", plan.Running);
        Add(answer, "all_day", plan.AllDay);
        Add(answer, "timeline", plan.Timeline);
        if (plan.Timeline.Count > 0)
            answer["now_after"] = plan.NowAt;
        Add(answer, "to_do", plan.ToDo);
        Add(answer, "tomorrow", plan.Tomorrow);
        Add(answer, "markets", plan.Markets);
        Add(answer, "headlines", plan.Headlines);
        return answer.ToJsonString();
    }

    internal async Task<string> WrapUpAsync(CancellationToken ct)
    {
        var recap = await wrapUp.GatherAsync(ct).ConfigureAwait(true);
        var answer = new JsonObject
        {
            ["date"] = Day(DateOnly.FromDateTime(this.Now)),
            ["done"] = Items(recap.Done),
            ["meetings"] = Items(recap.Meetings),
            ["open"] = Items(recap.Open)
        };
        return answer.ToJsonString();
    }

    static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static string Clock(DateTime at) => at.ToString("HH:mm", CultureInfo.InvariantCulture);

    static void Add(JsonObject answer, string name, IReadOnlyList<TodayEntry> entries)
    {
        if (entries.Count > 0)
            answer[name] = Entries(entries);
    }

    static JsonArray Entries(IReadOnlyList<TodayEntry> entries) => new(entries.Select(Entry).ToArray());

    static JsonNode Entry(TodayEntry entry)
    {
        var item = new JsonObject
        {
            ["kind"] = entry.Kind.ToString().ToLowerInvariant(),
            ["title"] = entry.Title,
            ["day"] = Day(entry.Day)
        };
        if (entry.Start is { } start)
            item["start"] = Clock(start);
        if (entry.End is { } end)
            item["end"] = DateOnly.FromDateTime(end) == entry.Day ? Clock(end) : end.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        if (entry.Detail is { } detail)
            item["detail"] = detail;
        if (entry.Figure is { } figure)
            item["figure"] = figure;
        if (entry.Urgent)
            item["urgent"] = true;
        if (entry.Url is { } url)
            item["url"] = url;
        return item;
    }

    static JsonNode Glance(TodayGlance glance)
    {
        var item = new JsonObject { ["title"] = glance.Title, ["value"] = glance.Value };
        if (glance.Detail is { } detail)
            item["detail"] = detail;
        return item;
    }

    static JsonArray Items(IReadOnlyList<DayRecapItem> items) => new(items.Select(i =>
    {
        var item = new JsonObject { ["title"] = i.Title };
        if (i.At is { } at)
            item["at"] = Clock(at);
        if (i.Detail is { } detail)
            item["detail"] = Cut(detail, MostDetail);
        if (i.Overdue)
            item["overdue"] = true;
        return (JsonNode)item;
    }).ToArray());
}
