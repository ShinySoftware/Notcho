using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Notcho.Chips;

/// <summary>
/// A tool for the Assistant written by hand: its name, what it's for, its parameters' JSON schema, and what it does with
/// them. Made this way rather than from a method by reflection, which NativeAOT can't do, so every chip's tools are
/// written alike (see <see cref="IAiToolSource"/>).
/// </summary>
public sealed class HandMadeTool(string name, string description, string schema, Func<AIFunctionArguments, CancellationToken, Task<string>> run) : AIFunction
{
    readonly JsonElement parameters = JsonDocument.Parse(schema).RootElement.Clone();

    public override string Name => name;
    public override string Description => description;
    public override JsonElement JsonSchema => this.parameters;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
        => await run(arguments, cancellationToken).ConfigureAwait(false);
}

/// <summary>
/// Reads a tool's arguments however they came: as .NET values when a test or a client hands them over so, or as the
/// JSON elements a model's call is parsed into. A missing or blank argument is null, never an empty string.
/// </summary>
public static class ToolArgs
{
    /// <summary>A text argument, or null when it's missing or blank.</summary>
    public static string? Text(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value)
        ? value switch
        {
            string s when s.Trim().Length > 0 => s,
            JsonElement { ValueKind: JsonValueKind.String } e when e.GetString()!.Trim().Length > 0 => e.GetString(),
            JsonElement { ValueKind: JsonValueKind.Number } e => e.GetRawText(),
            _ => null
        }
        : null;

    /// <summary>A number argument, read from a number or from text that is one; null when it's neither.</summary>
    public static double? Number(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value)
        ? value switch
        {
            double d => d,
            int i => i,
            long l => l,
            float f => f,
            decimal m => (double)m,
            JsonElement { ValueKind: JsonValueKind.Number } e => e.GetDouble(),
            JsonElement { ValueKind: JsonValueKind.String } e when Double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            string s when Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        }
        : null;

    /// <summary>A yes-or-no argument; false when it's missing.</summary>
    public static bool Flag(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value) && value switch
    {
        bool b => b,
        JsonElement { ValueKind: JsonValueKind.True } => true,
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() == "true",
        string s => s == "true",
        _ => false
    };

    /// <summary>
    /// A list of texts: an array of strings, or one string with commas between its parts, as models sometimes send a
    /// list. Blank parts are left out.
    /// </summary>
    public static IReadOnlyList<string> Texts(AIFunctionArguments args, string name)
    {
        if (!args.TryGetValue(name, out var value))
            return [];
        IEnumerable<string?> parts = value switch
        {
            JsonElement { ValueKind: JsonValueKind.Array } array => array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()),
            JsonElement { ValueKind: JsonValueKind.String } e => e.GetString()!.Split(','),
            IEnumerable<string> strings => strings,
            string s => s.Split(','),
            _ => []
        };
        return parts.Where(p => !String.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
    }
}

/// <summary>
/// The same reading as <see cref="ToolArgs"/>, in the shape the Minutes, Today, Uptime and Ports tools were written in:
/// text trimmed, whole numbers, days written <c>yyyy-MM-dd</c>, and long text cut at a word for the model's context.
/// </summary>
public static class AiToolKit
{
    /// <summary>A tool by hand: <paramref name="schema"/> is its parameters' JSON schema, <paramref name="run"/> what it answers.</summary>
    public static AIFunction Tool(string name, string description, string schema, Func<AIFunctionArguments, CancellationToken, Task<string>> run)
        => new HandMadeTool(name, description, schema, run);

    /// <summary>An argument's text, trimmed; null when it's missing, empty or not text.</summary>
    public static string? Text(AIFunctionArguments args, string name) => ToolArgs.Text(args, name)?.Trim();

    /// <summary>Whether an argument is true, as a boolean or the text <c>true</c>.</summary>
    public static bool Flag(AIFunctionArguments args, string name) => ToolArgs.Flag(args, name);

    /// <summary>An argument's whole number, sent as a number or as its digits; null when it's missing or isn't one.</summary>
    public static int? Number(AIFunctionArguments args, string name) => args.TryGetValue(name, out var value)
        ? value switch
        {
            int i => i,
            long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
            double d when d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue => (int)d,
            JsonElement { ValueKind: JsonValueKind.Number } e when e.TryGetInt32(out var n) => n,
            JsonElement { ValueKind: JsonValueKind.String } e when Int32.TryParse(e.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            string s when Int32.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => null
        }
        : null;

    /// <summary>An argument's day, written <c>yyyy-MM-dd</c>; null when it's missing or isn't one.</summary>
    public static DateOnly? Day(AIFunctionArguments args, string name)
        => DateOnly.TryParseExact(Text(args, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>
    /// <paramref name="text"/> cut to <paramref name="most"/> characters at a word where there's one near, so a long
    /// transcript doesn't fill the model's context; whether it was cut is said by the caller.
    /// </summary>
    public static string Cut(string text, int most)
    {
        if (text.Length <= most)
            return text;
        var space = text.LastIndexOf(' ', most - 1, Math.Min(most, 80));
        return text[..(space > 0 ? space : most)].TrimEnd() + "…";
    }
}
