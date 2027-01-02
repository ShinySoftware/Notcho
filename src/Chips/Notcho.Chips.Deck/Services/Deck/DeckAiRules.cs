using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>Why the Assistant may not run an action, from <see cref="DeckAiRules.Refusal"/>.</summary>
public enum DeckAiRefusal
{
    /// <summary>It may.</summary>
    None,
    /// <summary>No action has that id, or it's a part of the deck rather than something a key does (a folder, several at once).</summary>
    Unknown,
    /// <summary>Only the person's own press may start or stop it: recording a meeting.</summary>
    PersonOnly,
    /// <summary>Only the person's own press may start it, and it isn't on, so running it would start it.</summary>
    StartsOnlyByPerson,
    /// <summary>It needs a script, or an address, a file or some text that only a key's editor gives.</summary>
    NeedsPicking,
    /// <summary>The Assistant has a tool of its own for it, which waits for what it makes (<see cref="DeckAiRules.OwnTools"/>).</summary>
    OwnTool,
    /// <summary>The person set it to Never in Settings ▸ Assistant ▸ Tools.</summary>
    Never
}

/// <summary>What was wrong with the parameters the Assistant gave, from <see cref="DeckAiRules.Read"/>.</summary>
public enum DeckAiProblem
{
    None,
    /// <summary>The action has no parameter of that name.</summary>
    NoSuchParameter,
    /// <summary>The parameter is one only a key's editor gives (an address, a file).</summary>
    CantBeGiven,
    /// <summary>A value was given to an action that takes none.</summary>
    TakesNothing,
    NotANumber,
    /// <summary>Not one of the parameter's choices, by its value or its name.</summary>
    NoSuchChoice,
    /// <summary>Neither one of the colour's swatches nor a #RRGGBB code.</summary>
    NotAColour,
    /// <summary>A choice the action can't do without, and has no default for, wasn't given.</summary>
    NeedsValue
}

/// <summary>The parameters read for a run, or what was wrong with them and which one it was.</summary>
public sealed record DeckAiReading(IReadOnlyDictionary<string, string> Parameters, DeckAiProblem Problem = DeckAiProblem.None, DeckParameter? Parameter = null, string? Given = null)
{
    public bool IsOk => this.Problem == DeckAiProblem.None;
}

/// <summary>
/// The rules of the Assistant's Deck tools, with no view, clock or model: which actions it's shown, which it may run,
/// what a search for one finds, and how what it says it wants becomes a key's parameters. The same as the notch's search
/// where both do something: an action that needs an address, a file or a script is left to a key, and a number or a named
/// choice or colour is filled in.
/// </summary>
public static partial class DeckAiRules
{
    /// <summary>
    /// What only the person's own press may start or stop, never the model: recording a meeting (AGENTS.md: nothing may
    /// start it on its own, and stopping is a deliberate press).
    /// </summary>
    public static readonly IReadOnlySet<string> PersonOnly = new HashSet<string>(StringComparer.Ordinal) { "minutes.record" };

    /// <summary>
    /// What only the person's own press may start, though the model may stop it once it's on: the camera bubble, On air's
    /// cards and the lights following the music, each of which AGENTS.md says goes up only from a press, and push to talk
    /// (Dictation's and the Assistant's), which listens for the person.
    /// </summary>
    public static readonly IReadOnlySet<string> StartsOnlyByPerson = new HashSet<string>(StringComparer.Ordinal)
    {
        "mirror.bubble", "onair.lowerthird", "onair.brb", "lights.music",
        // Push to talk opens the microphone for the person: held, or tapped, it's theirs.
        "dictation.talk", "assistant.talk",
        // A recording of the screen starts only with the person there to see what it takes.
        "capture.record"
    };

    /// <summary>
    /// Actions the Assistant does with a tool of its own instead, by the tool's name: a screenshot, which a key only
    /// starts (an area waits for the person's drag), where <c>capture_screenshot</c> waits for the file and says where it
    /// went. Not listed to the model, and running one points it at the tool.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> OwnTools = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["capture.area"] = "capture_screenshot",
        ["capture.window"] = "capture_screenshot",
        ["capture.screen"] = "capture_screenshot"
    };

    /// <summary>Parts of the deck rather than things a key does: a folder, going back, nothing, and several at once (whose steps are a key's own).</summary>
    public static readonly IReadOnlySet<string> NotActions = new HashSet<string>(StringComparer.Ordinal)
    {
        DeckActionIds.Folder, DeckActionIds.Back, DeckActionIds.None, DeckActionIds.Multi
    };

    [GeneratedRegex("^#?([0-9a-fA-F]{6})$")]
    private static partial Regex Hex { get; }

    /// <summary>
    /// Whether <c>list_actions</c> shows it: available here, something a key does, needing nothing only a key's editor
    /// gives, and not set to Never by the person (<paramref name="choice"/>, its choice in Settings ▸ Assistant ▸ Tools).
    /// </summary>
    public static bool IsListed(DeckAction action, AiToolChoice choice = AiToolChoice.Allowed)
        => IsOffered(action) && !action.NeedsPicking && !OwnTools.ContainsKey(action.Id) && choice != AiToolChoice.Never;

    /// <summary>Whether Settings ▸ Assistant ▸ Tools lists it under <c>run_action</c>: available here and something a key does.</summary>
    public static bool IsOffered(DeckAction action) => action.IsAvailable && !NotActions.Contains(action.Id);

    /// <summary>
    /// Its choice before the person picks one: Ask first for what runs scripts or Shortcuts (left to a key for now, as they
    /// need one picked, so this holds for any that comes to need none), Allowed for the rest.
    /// </summary>
    public static AiToolChoice DefaultChoice(DeckAction action) => action.NeedsScripts ? AiToolChoice.AskFirst : AiToolChoice.Allowed;

    /// <summary>What limits its choice in Settings: only the person (no choice), its own tool (that tool's choice), a key's editor (no choice), or only stopping it.</summary>
    public static AiToolPartRule RuleOf(DeckAction action)
    {
        if (PersonOnly.Contains(action.Id))
            return AiToolPartRule.PersonOnly;
        if (OwnTools.ContainsKey(action.Id))
            return AiToolPartRule.OwnTool;
        if (action.NeedsPicking)
            return AiToolPartRule.OnAKey;
        return StartsOnlyByPerson.Contains(action.Id) ? AiToolPartRule.OnlyToStop : AiToolPartRule.None;
    }

    /// <summary>
    /// Why the model may not run <paramref name="action"/> now; <paramref name="isOn"/> is whether it's lit, so a press would
    /// stop it, and <paramref name="choice"/> the person's choice for it. Never refuses it even when it's named directly.
    /// </summary>
    public static DeckAiRefusal Refusal(DeckAction? action, bool isOn, AiToolChoice choice = AiToolChoice.Allowed)
    {
        if (action == null || NotActions.Contains(action.Id))
            return DeckAiRefusal.Unknown;
        if (PersonOnly.Contains(action.Id))
            return DeckAiRefusal.PersonOnly;
        if (OwnTools.ContainsKey(action.Id))
            return DeckAiRefusal.OwnTool;
        if (choice == AiToolChoice.Never)
            return DeckAiRefusal.Never;
        if (StartsOnlyByPerson.Contains(action.Id) && !isOn)
            return DeckAiRefusal.StartsOnlyByPerson;
        if (action.NeedsPicking)
            return DeckAiRefusal.NeedsPicking;
        return DeckAiRefusal.None;
    }

    /// <summary>
    /// The listed actions a search finds, in the catalogue's order: every word asked for starts a word of the action's id,
    /// name, group or one of its choices, ignoring case and accents; failing that, those any word does. Everything listed
    /// for no query. <paramref name="choiceOf"/> gives each action's choice, so what's Never is never found.
    /// </summary>
    public static IReadOnlyList<DeckAction> Find(IEnumerable<DeckAction> actions, string? query, Func<DeckAction, AiToolChoice>? choiceOf = null)
    {
        var listed = actions.Where(a => IsListed(a, choiceOf?.Invoke(a) ?? AiToolChoice.Allowed)).ToList();
        var wanted = Words(query ?? "");
        if (wanted.Count == 0)
            return listed;
        var texts = listed.Select(a => (Action: a, Words: WordsOf(a))).ToList();
        var all = texts.Where(t => wanted.All(w => t.Words.Any(word => word.StartsWith(w, StringComparison.Ordinal)))).Select(t => t.Action).ToList();
        if (all.Count > 0)
            return all;
        return texts.Where(t => wanted.Any(w => t.Words.Any(word => word.StartsWith(w, StringComparison.Ordinal)))).Select(t => t.Action).ToList();
    }

    static List<string> WordsOf(DeckAction action)
    {
        var choices = action.Parameters.Where(p => DeckAction.CanBeSaid(p.Kind)).SelectMany(p => p.Choices()).Select(c => c.Title);
        return Words(String.Join(' ', new[] { action.Id, action.Name, action.Group }.Concat(choices)));
    }

    /// <summary>
    /// The parameters for a run from what the model gave: <paramref name="value"/> goes to the action's number when it's
    /// one and the action takes a number, else to its choice or colour, else to its number (as the search fills them);
    /// <paramref name="named"/> sets parameters by name. A number is clamped to its range, a choice is found by its value
    /// or its name, a colour is a swatch or a #RRGGBB code. Anything left out is the action's default.
    /// </summary>
    public static DeckAiReading Read(DeckAction action, string? value, IReadOnlyDictionary<string, string>? named)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, text) in (named ?? new Dictionary<string, string>()).Where(n => !String.IsNullOrWhiteSpace(n.Value)))
        {
            var parameter = action.Parameters.FirstOrDefault(p => String.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (parameter == null)
                return new DeckAiReading(parameters, DeckAiProblem.NoSuchParameter, Given: name);
            if (!DeckAction.CanBeSaid(parameter.Kind))
                return new DeckAiReading(parameters, DeckAiProblem.CantBeGiven, parameter, name);
            var problem = Fill(parameter, text, parameters);
            if (problem != DeckAiProblem.None)
                return new DeckAiReading(parameters, problem, parameter, text);
        }

        if (!String.IsNullOrWhiteSpace(value))
        {
            var open = action.Parameters.Where(p => DeckAction.CanBeSaid(p.Kind) && !parameters.ContainsKey(p.Name)).ToList();
            var number = open.FirstOrDefault(p => p.Kind == DeckParameterKind.Number);
            var choice = open.FirstOrDefault(p => p.Kind is DeckParameterKind.Choice or DeckParameterKind.Colour);
            var target = number != null && NumberOf(value) != null ? number : choice ?? number;
            if (target == null)
                return new DeckAiReading(parameters, DeckAiProblem.TakesNothing, Given: value);
            var problem = Fill(target, value, parameters);
            if (problem != DeckAiProblem.None)
                return new DeckAiReading(parameters, problem, target, value);
        }

        var missing = action.Parameters.FirstOrDefault(p => p.Kind is DeckParameterKind.Choice or DeckParameterKind.Colour
            && String.IsNullOrEmpty(p.Default) && !parameters.ContainsKey(p.Name));
        if (missing != null)
            return new DeckAiReading(parameters, DeckAiProblem.NeedsValue, missing);
        return new DeckAiReading(parameters);
    }

    /// <summary>Puts one parameter's value in <paramref name="parameters"/> as a key stores it, or says why it can't.</summary>
    static DeckAiProblem Fill(DeckParameter parameter, string text, Dictionary<string, string> parameters)
    {
        var said = text.Trim();
        switch (parameter.Kind)
        {
            case DeckParameterKind.Number:
                var number = NumberOf(said) ?? NumberOf(ChoiceOf(parameter, said)?.Value);
                if (number is not { } n)
                    return DeckAiProblem.NotANumber;
                var clamped = parameter.Maximum > parameter.Minimum ? Math.Clamp(n, parameter.Minimum, parameter.Maximum) : n;
                parameters[parameter.Name] = clamped.ToString(CultureInfo.InvariantCulture);
                return DeckAiProblem.None;
            case DeckParameterKind.Choice:
                if (ChoiceOf(parameter, said) is not { } choice)
                    return DeckAiProblem.NoSuchChoice;
                parameters[parameter.Name] = choice.Value;
                return DeckAiProblem.None;
            default:
                var swatch = ChoiceOf(parameter, said);
                var hex = Hex.Match(said);
                if (swatch == null && !hex.Success)
                    return DeckAiProblem.NotAColour;
                parameters[parameter.Name] = swatch?.Value ?? "#" + hex.Groups[1].Value.ToUpperInvariant();
                return DeckAiProblem.None;
        }
    }

    /// <summary>One of the parameter's choices: by its value exactly, then by its name, then the only one whose name has every word said.</summary>
    static DeckChoice? ChoiceOf(DeckParameter parameter, string said)
    {
        var choices = parameter.Choices();
        var byValue = choices.FirstOrDefault(c => String.Equals(c.Value, said, StringComparison.OrdinalIgnoreCase));
        if (byValue != null)
            return byValue;
        var folded = String.Join(' ', Words(said));
        var byName = choices.FirstOrDefault(c => String.Join(' ', Words(c.Title)) == folded);
        if (byName != null)
            return byName;
        var wanted = Words(said);
        var close = wanted.Count == 0
            ? []
            : choices.Where(c => wanted.All(w => Words(c.Title).Any(word => word.StartsWith(w, StringComparison.Ordinal)))).Take(2).ToList();
        return close.Count == 1 ? close[0] : null;
    }

    static double? NumberOf(string? text)
        => Double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && Double.IsFinite(n) ? n : null;

    /// <summary>The words in some text, folded: lower case, without accents, split at anything not a letter or digit.</summary>
    internal static List<string> Words(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var kept = new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return kept.SplitWhere(c => !Char.IsLetterOrDigit(c));
    }

    static List<string> SplitWhere(this string text, Func<char, bool> separator)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var c in text)
        {
            if (separator(c))
            {
                if (word.Length > 0)
                    words.Add(word.ToString());
                word.Clear();
            }
            else
            {
                word.Append(c);
            }
        }
        if (word.Length > 0)
            words.Add(word.ToString());
        return words;
    }
}
