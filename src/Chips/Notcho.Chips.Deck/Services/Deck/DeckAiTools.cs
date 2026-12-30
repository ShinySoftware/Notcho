using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Deck;
using Notcho.Deck.Server;
using Notcho.Views;

namespace Notcho.Services.Deck;

/// <summary>
/// Every Deck action as the Assistant's: <c>list_actions</c> to find one (always given), and <c>run_action</c> to do it
/// as a key would (only with writing allowed in Settings ▸ Assistant). One tool for all of them rather than one each, so
/// the model's list stays short and no action's name can clash with another chip's tool. What may be run is
/// <see cref="DeckAiRules"/>; running goes through <see cref="DeckService.RunActionAsync"/>, as a press does. Written
/// by hand (a schema and a function each), as NativeAOT can't make tools from methods by reflection.
/// </summary>
/// <remarks>
/// Each action has its own choice in Settings ▸ Assistant ▸ Tools, as a part of <c>run_action</c> (<see cref="Describe"/>),
/// read through <see cref="IAiToolChoices"/>: one that's Never isn't listed and is refused by name; one that's Ask first is
/// marked <c>asks_first</c>, and the Assistant asks the person before it runs, never this source.
/// </remarks>
sealed class DeckAiTools(IEnumerable<IActionCatalog> catalogs, IChipHost chips, DeckService deck, IDispatcher dispatcher, DeckAiToolsLocalized l, IEnumerable<IAiToolChoices> choices) : IAiToolSource
{
    /// <summary>Where a run says it came from, for usage (<c>deck/&lt;id&gt;</c> with <c>from</c>).</summary>
    const string From = "assistant";

    public const string ListTool = "list_actions";
    public const string RunTool = "run_action";

    public string Id => "deck";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "square.grid.2x2.fill";
    public Color Tint => Ui.Blue;
    public bool IsAvailable => true;
    public bool HasWriteTools => true;
    public string? Instructions => l.Instructions;

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new DeckTool(ListTool,
            "Lists what Notcho can do as a Deck key would (sound, brightness, media, timers, lights, presenting and every feature's own), " +
            "each with its id, name, group, parameters (with their choices or ranges) and, where it's known, whether it's on now. " +
            "Actions marked person_only or starts_only_by_person can't be run by you (the second can be turned off once it's on); " +
            "one marked asks_first is confirmed by the user on a card before it runs.",
            """{"type":"object","properties":{"query":{"type":"string","description":"Words to look for in an action's name, group or choices (volume, lights, timer); every action when left out"}}}""",
            args => dispatcher.DispatchAsync(() => this.List(Text(args, "query"))));
        if (!write)
            yield break;

        yield return new DeckTool(RunTool,
            "Runs one of the actions from list_actions, as pressing its Deck key would, and says what happened and its state after.",
            """{"type":"object","properties":{"id":{"type":"string","description":"The action's id, from list_actions"},"value":{"type":"string","description":"Its number (minutes, percent), one of its choices by value or name, or a colour as #RRGGBB"},"parameters":{"type":"object","description":"Its parameters by name, from list_actions, for an action that takes more than one","additionalProperties":{"type":"string"}}},"required":["id"]}""",
            args => dispatcher.DispatchAsync(() => this.RunAsync(Text(args, "id"), Text(args, "value"), Named(args))));
    }

    /// <summary>
    /// The two tools as Settings lists them, every action a part of <c>run_action</c> with its own choice, under the
    /// catalogue's groups in its order.
    /// </summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new(ListTool, l.ListActionsTool, l.ListActionsToolAbout, Writes: false),
        new(RunTool, l.RunActionTool, l.RunActionToolAbout, Writes: true)
        {
            Parts = () => this.Actions().Where(DeckAiRules.IsOffered).Select(Part).ToList(),
            PartOf = args => this.PartFor(Text(args, "id"))
        }
    ];

    /// <summary>An action as a part of <c>run_action</c>: its id, name and group, its default and what limits its choice.</summary>
    static AiToolPart Part(DeckAction action) => new(action.Id, action.Name, action.Group)
    {
        Default = DeckAiRules.DefaultChoice(action),
        Rule = DeckAiRules.RuleOf(action),
        OwnTool = DeckAiRules.OwnTools.GetValueOrDefault(action.Id)
    };

    /// <summary>The part a call names by its action's id, read where the actions are (the main thread), as a run reads them.</summary>
    AiToolPart? PartFor(string? id)
    {
        var asked = id?.Trim() ?? "";
        AiToolPart? Find()
        {
            var actions = this.Actions();
            var action = actions.FirstOrDefault(a => a.Id == asked) ?? actions.FirstOrDefault(a => String.Equals(a.Id, asked, StringComparison.OrdinalIgnoreCase));
            return action != null && DeckAiRules.IsOffered(action) ? Part(action) : null;
        }
        return dispatcher.IsDispatchRequired ? dispatcher.DispatchAsync(Find).GetAwaiter().GetResult() : Find();
    }

    /// <summary>The person's choice for an action: its default when they've made none, or without the Assistant's settings.</summary>
    AiToolChoice ChoiceOf(DeckAction action)
    {
        var fallback = DeckAiRules.DefaultChoice(action);
        return choices.FirstOrDefault()?.ChoiceOf(RunTool, action.Id, fallback) ?? fallback;
    }

    /// <summary>Everything a key can do: the Deck's catalogue, or the chips' own actions without it, as the notch's search has them.</summary>
    IReadOnlyList<DeckAction> Actions()
        => catalogs.FirstOrDefault() is { } catalog
            ? catalog.Actions.ToList()
            : chips.DeckSources.OrderBy(s => s.Order).SelectMany(s => s.Actions).ToList();

    string List(string? query)
    {
        var found = new JsonArray();
        foreach (var action in DeckAiRules.Find(this.Actions(), query, this.ChoiceOf))
        {
            var item = new JsonObject
            {
                ["id"] = action.Id,
                ["name"] = action.Name,
                ["group"] = action.Group
            };
            var parameters = action.Parameters.Where(p => DeckAction.CanBeSaid(p.Kind)).Select(Describe).ToArray();
            if (parameters.Length > 0)
                item["parameters"] = new JsonArray(parameters);
            AddState(item, action, StateOf(action, Key(action, null)));
            if (DeckAiRules.PersonOnly.Contains(action.Id))
                item["person_only"] = true;
            if (DeckAiRules.StartsOnlyByPerson.Contains(action.Id))
                item["starts_only_by_person"] = true;
            if (this.ChoiceOf(action) == AiToolChoice.AskFirst)
                item["asks_first"] = true;
            found.Add((JsonNode)item);
        }
        return new JsonObject { ["actions"] = found }.ToJsonString();
    }

    async Task<string> RunAsync(string? id, string? value, IReadOnlyDictionary<string, string> named)
    {
        var actions = this.Actions();
        var asked = id?.Trim() ?? "";
        var action = actions.FirstOrDefault(a => a.Id == asked) ?? actions.FirstOrDefault(a => String.Equals(a.Id, asked, StringComparison.OrdinalIgnoreCase));
        var isOn = action != null && StateOf(action, Key(action, null)) is { IsActive: true } && action.Look.Stateful;
        var refusal = DeckAiRules.Refusal(action, isOn, action == null ? AiToolChoice.Allowed : this.ChoiceOf(action));
        if (refusal == DeckAiRefusal.Unknown || action == null)
        {
            var like = DeckAiRules.Find(actions, asked, this.ChoiceOf).Take(5).Select(a => (JsonNode)JsonValue.Create(a.Id)!).ToArray();
            return Answer(false, l.UnknownFormat(asked), like.Length > 0 ? new JsonArray(like) : null);
        }
        if (refusal != DeckAiRefusal.None)
            return Answer(false, this.Why(refusal, action));

        var reading = DeckAiRules.Read(action, value, named);
        if (!reading.IsOk)
            return Answer(false, this.Why(reading, action));

        var result = await deck.RunActionAsync(action, reading.Parameters, From);
        var answer = new JsonObject
        {
            ["done"] = result.Status == PressStatus.Ok,
            ["message"] = result.Status switch
            {
                PressStatus.Ok => l.DoneFormat(action.Name),
                PressStatus.Failed => l.FailedFormat(action.Name, result.Message ?? ""),
                _ => result.Message ?? l.NotNow
            }
        };
        AddState(answer, action, StateOf(action, Key(action, reading.Parameters)));
        return answer.ToJsonString();
    }

    string Why(DeckAiRefusal refusal, DeckAction action) => refusal switch
    {
        DeckAiRefusal.PersonOnly => l.PersonOnlyFormat(action.Name),
        DeckAiRefusal.StartsOnlyByPerson => l.StartsOnlyByPersonFormat(action.Name),
        DeckAiRefusal.OwnTool => l.OwnToolFormat(action.Name, DeckAiRules.OwnTools[action.Id]),
        DeckAiRefusal.Never => l.NeverFormat(action.Name),
        _ => l.NeedsPickingFormat(action.Name)
    };

    string Why(DeckAiReading reading, DeckAction action)
    {
        var parameter = reading.Parameter?.Name ?? reading.Given ?? "";
        return reading.Problem switch
        {
            DeckAiProblem.NoSuchParameter => l.NoSuchParameterFormat(action.Name, parameter),
            DeckAiProblem.CantBeGiven => l.CantBeGivenFormat(parameter),
            DeckAiProblem.TakesNothing => l.TakesNothingFormat(action.Name),
            DeckAiProblem.NotANumber => l.NotANumberFormat(parameter, reading.Given ?? ""),
            DeckAiProblem.NoSuchChoice => l.NoSuchChoiceFormat(parameter, reading.Given ?? ""),
            DeckAiProblem.NotAColour => l.NotAColourFormat(parameter, reading.Given ?? ""),
            _ => l.NeedsValueFormat(parameter)
        };
    }

    static string Answer(bool done, string message, JsonArray? like = null)
    {
        var answer = new JsonObject { ["done"] = done, ["message"] = message };
        if (like != null)
            answer["did_you_mean"] = like;
        return answer.ToJsonString();
    }

    /// <summary>A key for the action alone: what its state is read with, and what it runs with.</summary>
    static DeckKey Key(DeckAction action, IReadOnlyDictionary<string, string>? parameters)
        => new() { Id = $"{From}.{action.Id}", ActionId = action.Id, Parameters = parameters ?? new Dictionary<string, string>() };

    /// <summary>The action's state, or none when reading it fails: one feature's state never costs the model the list.</summary>
    static DeckActionState? StateOf(DeckAction action, DeckKey key)
    {
        try
        {
            return action.State(key);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Whether it's on (only for an action that has an on), and the label and value a key would show.</summary>
    static void AddState(JsonObject item, DeckAction action, DeckActionState? state)
    {
        if (state == null)
            return;
        if (action.Look.Stateful)
            item["on"] = state.IsActive;
        if (!String.IsNullOrWhiteSpace(state.Label))
            item["label"] = state.Label;
        if (!String.IsNullOrWhiteSpace(state.Value))
            item["value"] = state.Value;
    }

    /// <summary>A parameter as the model needs it: its name, what it is, its default, its range and unit, and its choices.</summary>
    static JsonNode Describe(DeckParameter parameter)
    {
        var item = new JsonObject
        {
            ["name"] = parameter.Name,
            ["title"] = parameter.Title,
            ["kind"] = parameter.Kind switch
            {
                DeckParameterKind.Number => "number",
                DeckParameterKind.Colour => "colour",
                _ => "choice"
            }
        };
        if (!String.IsNullOrEmpty(parameter.Default))
            item["default"] = parameter.Default;
        if (parameter.Unit != null)
            item["unit"] = parameter.Unit;
        if (parameter.Maximum > parameter.Minimum)
        {
            item["minimum"] = parameter.Minimum;
            item["maximum"] = parameter.Maximum;
        }
        var choices = parameter.Choices();
        if (choices.Count > 0)
            item["choices"] = new JsonArray(choices.Select(c => (JsonNode)new JsonObject { ["value"] = c.Value, ["name"] = c.Title }).ToArray());
        return item;
    }

    static string? Text(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value) ? TextOf(value) : null;

    static string? TextOf(object? value) => value switch
    {
        string s when s.Trim().Length > 0 => s,
        JsonElement { ValueKind: JsonValueKind.String } e when e.GetString()!.Trim().Length > 0 => e.GetString(),
        JsonElement { ValueKind: JsonValueKind.Number } e => e.GetRawText(),
        JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False } e => e.GetRawText(),
        double or int or long or float or decimal => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => null
    };

    /// <summary>The parameters given by name, as text whatever JSON they came as.</summary>
    static IReadOnlyDictionary<string, string> Named(AIFunctionArguments args)
    {
        var named = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!args.TryGetValue("parameters", out var value))
            return named;
        if (value is JsonElement { ValueKind: JsonValueKind.Object } element)
        {
            foreach (var property in element.EnumerateObject())
                named[property.Name] = TextOf(property.Value) ?? "";
        }
        else if (value is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var (key, item) in pairs)
                named[key] = TextOf(item) ?? "";
        }
        return named;
    }

    /// <summary>A tool by hand: its name, what it's for, its parameters' JSON schema, and what it does with them.</summary>
    sealed class DeckTool(string name, string description, string schema, Func<AIFunctionArguments, Task<string>> run) : AIFunction
    {
        readonly JsonElement parameters = JsonDocument.Parse(schema).RootElement.Clone();

        public override string Name => name;
        public override string Description => description;
        public override JsonElement JsonSchema => this.parameters;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
            => await run(arguments);
    }
}
