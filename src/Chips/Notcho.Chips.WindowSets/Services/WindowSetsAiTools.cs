using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;
using static Notcho.Chips.AiToolKit;

namespace Notcho.Services;

/// <summary>
/// The Assistant's window set tools: the saved sets by name always, and opening one only with writing allowed in Settings ▸
/// Assistant, through <see cref="WindowSetsService.OpenAsync"/>, so its apps are opened and its windows put back as the side's
/// shelf and the Deck key do. Saving a set is left to the person. Never a set's name in the usage actions.
/// </summary>
/// <remarks>Registered by <c>chip.AiTools</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
sealed class WindowSetsAiTools(WindowSetsService sets, IDispatcher dispatcher, WindowSetsAiToolsLocalized l) : IAiToolSource
{
    public string Id => "windowsets";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "rectangle.3.group";
    public Color Tint => Ui.Green;
    public bool IsAvailable => sets.IsSupported;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "windowsets_list gives the window sets the user saved on this computer: each a name and its apps. windowsets_open " +
        "opens one by name, starting its apps where they've quit and putting their windows back where they were.";

    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("windowsets_list", l.ListTool, l.ListToolAbout, Writes: false),
        new("windowsets_open", l.OpenTool, l.OpenToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return Tool("windowsets_list",
            "Lists the saved window sets, each with its name and its apps in order.",
            """{"type":"object","properties":{}}""",
            (_, _) => dispatcher.DispatchAsync(this.List));
        if (!write)
            yield break;
        yield return Tool("windowsets_open",
            "Opens a saved window set by its name from windowsets_list: its apps are started where they've quit and its windows put back.",
            """{"type":"object","properties":{"name":{"type":"string"}},"required":["name"]}""",
            (args, ct) => this.OpenAsync(Text(args, "name"), ct));
    }

    internal string List()
    {
        var list = new JsonArray();
        foreach (var set in sets.Sets)
        {
            // Added as a JsonNode: the generic Add<T> would reach for reflection, which NativeAOT hasn't.
            JsonNode item = new JsonObject { ["name"] = set.Name, ["apps"] = new JsonArray(set.Windows.Select(w => (JsonNode?)w.App).ToArray()) };
            list.Add(item);
        }
        return new JsonObject { ["sets"] = list }.ToJsonString();
    }

    internal async Task<string> OpenAsync(string? name, CancellationToken ct)
    {
        if (name == null)
            return "A set is opened by its name.";
        var found = await dispatcher.DispatchAsync(() => sets.Sets.FirstOrDefault(s => String.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))).ConfigureAwait(false);
        if (found == null)
            return "No set has that name; windowsets_list lists them.";
        if (!await dispatcher.DispatchAsync(() => sets.IsTrusted).ConfigureAwait(false))
            return "Notcho isn't allowed to move other apps' windows yet: Settings ▸ Window sets says how to allow it.";
        await dispatcher.DispatchAsync(() => sets.OpenAsync(found.Name, "assistant", ct)).ConfigureAwait(false);
        return "Opened " + found.Name + ".";
    }
}
