using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Assistant's task tools: reading the lists always; adding a task and checking one off only with writing allowed in
/// Settings ▸ Assistant. Written by hand (a schema and a function each) rather than made from methods by reflection,
/// which NativeAOT can't do; what they answer is JSON built from nodes.
/// </summary>
sealed class TasksAiTools(TasksService tasks, IDispatcher dispatcher, TimeProvider time, TasksAiToolsLocalized l, TasksChipLocalized chip) : IAiToolSource
{
    public string Id => "tasks";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "checklist";
    public Color Tint => Ui.Orange;
    public bool IsAvailable => true;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "You can read the user's task lists with list_tasks. Days are yyyy-MM-dd and times HH:mm in the user's local time. " +
        "Before checking off a task, say which one.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("list_tasks", l.ListTasksTool, l.ListTasksToolAbout, Writes: false),
        new("add_task", l.AddTaskTool, l.AddTaskToolAbout, Writes: true),
        new("complete_task", l.CompleteTaskTool, l.CompleteTaskToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new TaskTool("list_tasks",
            "Lists the user's tasks, with each one's id, list, due day and time, star, My Day, steps and note. The lists are given too.",
            """{"type":"object","properties":{"list":{"type":"string","description":"Only this list, by name"},"include_done":{"type":"boolean","description":"Include checked-off tasks"}}}""",
            args => dispatcher.DispatchAsync(() => this.List(Text(args, "list"), Flag(args, "include_done"))));
        if (!write)
            yield break;

        yield return new TaskTool("add_task",
            "Adds a task to the user's lists.",
            """{"type":"object","properties":{"text":{"type":"string"},"list":{"type":"string","description":"The list's name; the first list if not given"},"due":{"type":"string","description":"yyyy-MM-dd"},"time":{"type":"string","description":"HH:mm, with due"},"important":{"type":"boolean"},"my_day":{"type":"boolean","description":"Put it on today's My Day"},"notes":{"type":"string"},"steps":{"type":"array","items":{"type":"string"}}},"required":["text"]}""",
            args => dispatcher.DispatchAsync(() => this.Add(args)));
        yield return new TaskTool("complete_task",
            "Checks a task off by its id, from list_tasks.",
            """{"type":"object","properties":{"id":{"type":"string"}},"required":["id"]}""",
            args => dispatcher.DispatchAsync(() =>
            {
                if (Text(args, "id") is not { } id || tasks.Find(id) is not { IsDone: false })
                    return "No task to do has that id.";
                tasks.Toggle(id);
                return "Checked off.";
            }));
    }

    string ListName(TaskList list) => tasks.NameOf(list, chip.Tasks);

    TaskList? ListCalled(string? name) => name == null
        ? null
        : tasks.Lists.FirstOrDefault(list => String.Equals(this.ListName(list), name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    string List(string? listName, bool includeDone)
    {
        var only = this.ListCalled(listName);
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var found = new JsonArray();
        foreach (var task in tasks.Tasks.Where(t => (includeDone || !t.IsDone) && (only == null || t.List == only.Id)))
        {
            var item = new JsonObject
            {
                ["id"] = task.Id,
                ["text"] = task.Text,
                ["list"] = tasks.ListNamed(task.List) is { } list ? this.ListName(list) : null,
                ["done"] = task.IsDone
            };
            if (task.Due is { } due)
                item["due"] = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (task.At is { } at)
                item["time"] = at.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (task.Important)
                item["important"] = true;
            if (task.MyDay == today)
                item["my_day"] = true;
            if (task.Repeat != TaskRepeat.Never)
                item["repeat"] = task.Repeat.ToString();
            if (task.Notes != null)
                item["notes"] = task.Notes;
            if (task.Steps.Count > 0)
                item["steps"] = new JsonArray(task.Steps.Select(s => (JsonNode)new JsonObject { ["text"] = s.Text, ["done"] = s.Done }).ToArray());
            found.Add((JsonNode)item);
        }
        return new JsonObject
        {
            ["lists"] = new JsonArray(tasks.Lists.Select(list => (JsonNode)JsonValue.Create(this.ListName(list))!).ToArray()),
            ["tasks"] = found
        }.ToJsonString();
    }

    string Add(AIFunctionArguments args)
    {
        if (Text(args, "text") is not { } text)
            return "A task needs its text.";
        var list = this.ListCalled(Text(args, "list"));
        if (Text(args, "list") != null && list == null)
            return "There's no list of that name; list_tasks gives the lists.";

        var view = Flag(args, "my_day") ? TaskViews.MyDay : TaskViews.Of(list?.Id ?? TaskLists.Default);
        if (tasks.Add(text, view) is not { } task)
            return "A task needs its text.";
        if (list != null && view == TaskViews.MyDay)
            tasks.Move(task.Id, list.Id);
        if (DateOnly.TryParseExact(Text(args, "due"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due))
        {
            TimeOnly? at = TimeOnly.TryParseExact(Text(args, "time"), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
            tasks.SetDue(task.Id, due, at);
        }
        if (Flag(args, "important"))
            tasks.ToggleImportant(task.Id);
        if (Text(args, "notes") is { } notes)
            tasks.SetNotes(task.Id, notes);
        if (args.TryGetValue("steps", out var steps) && steps is JsonElement { ValueKind: JsonValueKind.Array } array)
        {
            foreach (var step in array.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String))
                tasks.AddStep(task.Id, step.GetString()!);
        }
        return "Added, with id " + task.Id + ".";
    }

    static string? Text(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value)
        ? value switch
        {
            string s when s.Trim().Length > 0 => s,
            JsonElement { ValueKind: JsonValueKind.String } e when e.GetString()!.Trim().Length > 0 => e.GetString(),
            _ => null
        }
        : null;

    static bool Flag(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value) && value switch
    {
        bool b => b,
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() == "true",
        _ => false
    };

    /// <summary>A tool by hand: its name, what it's for, its parameters' JSON schema, and what it does with them.</summary>
    sealed class TaskTool(string name, string description, string schema, Func<AIFunctionArguments, Task<string>> run) : AIFunction
    {
        readonly JsonElement parameters = JsonDocument.Parse(schema).RootElement.Clone();

        public override string Name => name;
        public override string Description => description;
        public override JsonElement JsonSchema => this.parameters;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
            => await run(arguments);
    }
}
