using Microsoft.Extensions.AI;
using Notcho.Screen;

namespace Notcho.Services;

/// <summary>
/// One of Claude's own toolsets (computer use, <c>computer_toolset_20260801</c>), offered to a turn as a function so the
/// conversation library runs its calls as it runs any tool's. <see cref="ClaudeChatClient"/> declares it as the toolset
/// rather than a function, turns each of the model's calls (<c>left_click</c>, <c>type</c>, ..., each carrying the
/// toolset's name) into a call of this one function with the member's name in <see cref="ComputerUseSteps.ActionArgument"/>,
/// and sends each call and its result back as the toolset's again. Every other service is given no toolset: it's left
/// out of what they're sent, as the OpenAI client has no use for it.
/// </summary>
abstract class ClaudeToolset : AIFunction
{
    /// <summary>The toolset's type on the wire, such as <c>computer_toolset_20260801</c>.</summary>
    public abstract string ToolsetType { get; }

    /// <summary>The toolset's name on its calls and results, such as <c>computer</c>.</summary>
    public abstract string ToolsetName { get; }

    /// <summary>Members switched off where it's declared.</summary>
    public virtual IReadOnlyList<string> Off => [];

    /// <summary>
    /// The function each toolset's calls are, by the toolset's name: how a call is read back from a reply, and how a call
    /// already in the conversation is told apart when it's sent again (the function's name is all that's stored).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> Functions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["computer"] = ComputerUseSteps.ToolName
    };

    /// <summary>
    /// Whether a model takes <c>computer_toolset_20260801</c>: every Claude model from Opus 4.8, Sonnet 5 and Haiku 5.5 on,
    /// and the Fable and Mythos models. The ones before it (Opus 4.7 and earlier, Sonnet 4.x, Haiku 4.5, Claude 3) had only
    /// the earlier beta tool, which Notcho doesn't send.
    /// </summary>
    internal static bool TakesComputer(string? model)
    {
        var id = (model ?? "").ToLowerInvariant();
        if (!id.StartsWith("claude-", StringComparison.Ordinal))
            return false;
        string[] before = ["claude-3", "claude-opus-4-7", "claude-opus-4-6", "claude-opus-4-5", "claude-opus-4-1", "claude-opus-4-0", "claude-opus-4-2",
            "claude-sonnet-4", "claude-haiku-4", "claude-haiku-3"];
        return !before.Any(b => id.StartsWith(b, StringComparison.Ordinal)) && id != "claude-opus-4";
    }

    /// <summary>The toolset a function's calls belong to, by the function's name; null for an ordinary function.</summary>
    internal static string? ToolsetOf(string? function) => function == null ? null : Functions.FirstOrDefault(f => f.Value == function).Key;
}
