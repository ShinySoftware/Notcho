using Microsoft.Extensions.AI;

namespace Notcho.Services;

/// <summary>
/// The rules of the person's per-tool choices (Settings ▸ Assistant ▸ Tools), with no view or model: how they're stored,
/// which tools a source lists, and what a call's choice comes to when both the tool and one of its parts have one.
/// </summary>
public static class AssistantToolRules
{
    /// <summary>What a choice is stored under: a tool's name, or a part's as <c>tool/part</c> (tool names have no slash).</summary>
    public static string Key(string tool, string? part) => part == null ? tool : tool + "/" + part;

    /// <summary>One stored choice: <c>key|choice</c>, the choice by its name.</summary>
    public static string Line(string key, AiToolChoice choice) => key + "|" + choice;

    /// <summary>The stored choices by key; a line that can't be read (a choice a newer Notcho added) is left out, so its default holds.</summary>
    public static IReadOnlyDictionary<string, AiToolChoice> Read(IEnumerable<string> lines)
    {
        var choices = new Dictionary<string, AiToolChoice>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var bar = line.LastIndexOf('|');
            var key = bar > 0 ? line[..bar] : "";
            if (key.Length > 0 && Enum.TryParse<AiToolChoice>(line[(bar + 1)..], ignoreCase: false, out var choice) && Enum.IsDefined(choice))
                choices[key] = choice;
        }
        return choices;
    }

    /// <summary>
    /// The stored lines with <paramref name="key"/>'s choice changed: dropped when it's the tool's default, so nothing is
    /// stored for a choice never made, and a default changed later reaches everyone who left it alone.
    /// </summary>
    public static IReadOnlyList<string> With(IEnumerable<string> lines, string key, AiToolChoice choice, AiToolChoice fallback)
    {
        var kept = Read(lines).Where(c => c.Key != key).Select(c => Line(c.Key, c.Value)).ToList();
        if (choice != fallback)
            kept.Add(Line(key, choice));
        return kept;
    }

    /// <summary>
    /// A source's tools as Settings lists them: every one it can give, in its own order, by what it says of it, or by the
    /// tool's own name and description when it says nothing; a tool it gives only with writing allowed counts as one that
    /// changes things whatever it said. Reading the tools is the source's own, which never fails the page.
    /// </summary>
    public static IReadOnlyList<AiToolInfo> Infos(IAiToolSource source)
    {
        var read = Names(() => source.GetTools(false));
        var all = Names(() => source.GetTools(true));
        IReadOnlyList<AiToolInfo> described;
        try
        {
            described = source.Describe();
        }
        catch (Exception)
        {
            described = [];
        }
        var byName = described.GroupBy(i => i.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return all
            .Select(t => byName.TryGetValue(t.Name, out var info)
                ? info with { Writes = !read.Any(r => r.Name == t.Name) }
                : new AiToolInfo(t.Name, t.Name, FirstSentence(t.Description), !read.Any(r => r.Name == t.Name)))
            .ToList();
    }

    static List<AITool> Names(Func<IEnumerable<AITool>> tools)
    {
        try
        {
            return tools().DistinctBy(t => t.Name).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>A model's description of a tool cut to its first sentence, for a source that describes nothing in the person's words.</summary>
    internal static string FirstSentence(string? text)
    {
        var trimmed = (text ?? "").Trim();
        var stop = trimmed.IndexOf(". ", StringComparison.Ordinal);
        return stop > 0 ? trimmed[..(stop + 1)] : trimmed;
    }
}

/// <summary>The person's choices as a source sees them (see <see cref="IAiToolChoices"/>): the Assistant's settings.</summary>
[Singleton]
sealed class AssistantToolChoices(AssistantSettings settings) : IAiToolChoices
{
    public AiToolChoice ChoiceOf(string tool, string? part, AiToolChoice fallback) => settings.ToolChoice(tool, part, fallback);
}
