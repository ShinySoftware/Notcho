using Microsoft.Extensions.AI;
using Notcho.Views;
using Shiny.Calendar.Extensions.AI;

namespace Notcho.Services;

/// <summary>
/// The Assistant's calendar tools, from Shiny.Calendar's own: listing calendars and searching and reading events always,
/// creating, moving and deleting events only with writing allowed in Settings ▸ Assistant. Only once calendar access was
/// given (asked for in Settings ▸ Calendar: the tools never ask themselves).
/// </summary>
sealed class CalendarAiTools(CalendarService calendar, IServiceProvider services, CalendarAiToolsLocalized l) : IAiToolSource
{
    /// <summary>The tools that only read; every other one changes a calendar.</summary>
    static readonly HashSet<string> ReadOnly = ["list_calendars", "search_events", "get_event"];

    public string Id => "calendar";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "calendar";
    public Color Tint => Ui.Red;
    public bool IsAvailable => calendar.IsSupported && calendar.IsAuthorized;
    public string? Unavailable => calendar.IsSupported ? l.Unavailable : null;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "You can read the user's calendars. Times you give and take are in the user's local time zone unless they say " +
        "otherwise. Before deleting an event or moving an existing one, say exactly which event and what will change, " +
        "and wait for the user to agree.";

    // Built (with every capability) the first time they're asked for.
    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("list_calendars", l.ListCalendarsTool, l.ListCalendarsToolAbout, Writes: false),
        new("search_events", l.SearchEventsTool, l.SearchEventsToolAbout, Writes: false),
        new("get_event", l.GetEventTool, l.GetEventToolAbout, Writes: false),
        new("create_event", l.CreateEventTool, l.CreateEventToolAbout, Writes: true),
        new("update_event", l.UpdateEventTool, l.UpdateEventToolAbout, Writes: true),
        new("delete_event", l.DeleteEventTool, l.DeleteEventToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write) => services.GetRequiredService<CalendarAITools>().Tools
        .Where(t => write || ReadOnly.Contains(t.Name));
}
