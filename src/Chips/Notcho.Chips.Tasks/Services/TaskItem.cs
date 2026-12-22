using System.Text.Json.Serialization;

namespace Notcho.Services;

/// <summary>How often a task comes back once it's checked off: the next one is added, due the next time.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaskRepeat>))]
public enum TaskRepeat { Never, Daily, Weekdays, Weekly, Monthly, Yearly }

/// <summary>The order of what's still to do on every list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TaskSort>))]
public enum TaskSort { Due, Importance, Alphabetical, Created }

/// <summary>One step of a task, checked off on its own.</summary>
public sealed record TaskStep(string Id, string Text, bool Done = false);

/// <summary>
/// A list of the person's own. The first, <see cref="TaskLists.Default"/>, is always there: it holds what's added without
/// a list, and its <see cref="Name"/> is null until it's renamed, so it says Tasks in Notcho's language.
/// </summary>
/// <param name="Colour">Its place in <see cref="TaskLists.Colours"/>.</param>
public sealed record TaskList(string Id, string? Name, int Colour = 0)
{
    /// <summary>When it was added (UTC), which orders the lists the same on every computer.</summary>
    public DateTimeOffset Created { get; init; }

    /// <summary>When it was last changed (UTC): of two computers' copies, the later is kept (see <see cref="TaskMerge"/>).</summary>
    public DateTimeOffset? Changed { get; init; }

    /// <summary>Deleted, kept a while so another computer's copy doesn't bring it back.</summary>
    public bool Deleted { get; init; }
}

/// <param name="Completed">When it was checked off (UTC), or null while it's still to do.</param>
/// <param name="Due">The day it's due, or null for whenever.</param>
/// <param name="At">The time on <paramref name="Due"/> it's due, or null for any time that day.</param>
public sealed record TaskItem(string Id, string Text, DateTimeOffset Created, DateTimeOffset? Completed, DateOnly? Due = null, TimeOnly? At = null)
{
    public bool IsDone => this.Completed != null;

    /// <summary>When it's due as a local time: the start of its day when it has no time.</summary>
    [JsonIgnore]
    public DateTime? DueAt => this.Due?.ToDateTime(this.At ?? TimeOnly.MinValue);

    /// <summary>The list it's on (<see cref="TaskList.Id"/>); a task saved before there were lists is on the first.</summary>
    public string List { get; init; } = TaskLists.Default;

    /// <summary>Starred: it shows on Important, and first when sorted by importance.</summary>
    public bool Important { get; init; }

    /// <summary>The day it was put on My Day. My Day starts empty each morning, so only today's counts.</summary>
    public DateOnly? MyDay { get; init; }

    public string? Notes { get; init; }

    public IReadOnlyList<TaskStep> Steps { get; init; } = [];

    public TaskRepeat Repeat { get; init; }

    /// <summary>When to be reminded, local time.</summary>
    public DateTime? Remind { get; init; }

    /// <summary>The reminder at <see cref="Remind"/> has been given, so it isn't given again.</summary>
    public bool Reminded { get; init; }

    /// <summary>When it was last changed (UTC), or null for never since it was made: of two computers' copies, the later is kept.</summary>
    public DateTimeOffset? Changed { get; init; }

    /// <summary>Deleted, kept a while (without its words) so another computer's copy doesn't bring it back.</summary>
    public bool Deleted { get; init; }

    /// <summary>When it was last changed or made.</summary>
    [JsonIgnore]
    public DateTimeOffset Touched => this.Changed ?? this.Created;
}

/// <summary>Which tasks the tab shows: one of the smart lists, or one of the person's lists by its id.</summary>
public static class TaskViews
{
    public const string MyDay = "myday";
    public const string Important = "important";
    public const string Planned = "planned";
    public const string All = "all";

    /// <summary>The smart lists, in the order they're shown, before the person's own.</summary>
    public static readonly string[] Smart = [MyDay, Important, Planned, All];

    const string ListPrefix = "list:";

    public static string Of(string listId) => ListPrefix + listId;

    /// <summary>The list a view is, or null for a smart list.</summary>
    public static string? ListOf(string view) => view.StartsWith(ListPrefix, StringComparison.Ordinal) ? view[ListPrefix.Length..] : null;
}

public static class TaskLists
{
    /// <summary>The list that's always there. Never renamed: tasks from before lists are on it.</summary>
    public const string Default = "tasks";

    /// <summary>What a list is drawn in, by <see cref="TaskList.Colour"/>.</summary>
    public static readonly Color[] Colours =
    [
        Color.FromArgb("#0A84FF"), Color.FromArgb("#BF5AF2"), Color.FromArgb("#FF375F"), Color.FromArgb("#FF9F0A"),
        Color.FromArgb("#30D158"), Color.FromArgb("#64D2FF"), Color.FromArgb("#FFD60A"), Color.FromArgb("#5E5CE6")
    ];

    public static Color ColourOf(TaskList list) => Colours[((list.Colour % Colours.Length) + Colours.Length) % Colours.Length];
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(List<TaskItem>))]
[JsonSerializable(typeof(TaskItem))]
[JsonSerializable(typeof(TaskList))]
[JsonSerializable(typeof(List<TaskList>))]
sealed partial class TasksJson : JsonSerializerContext;
