using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.AI;

namespace Notcho.Chips;

/// <summary>
/// Tools a chip offers the Assistant: what lets the model read or change the chip's things (contacts, events) while it
/// answers. A chip registers one with <c>chip.AiTools&lt;T&gt;()</c> and never refers to the Assistant itself, so the
/// chip runs the same without it. Settings ▸ Assistant lists every source with a switch, and a second one for its
/// <see cref="HasWriteTools">writing tools</see>, and under them each tool <see cref="Describe">it describes</see> with
/// its own <see cref="AiToolChoice"/>; each turn is given the tools of the sources that are on and available, as chosen.
/// </summary>
/// <remarks>
/// A tool's name is what the model calls it by, and every source's tools go to the model together, so it is unique
/// across all chips (<c>search_contacts</c>, <c>search_events</c>): two of one name and the first one wins.
/// </remarks>
public interface IAiToolSource
{
    /// <summary>Stored with the Assistant's switches: lower case, unique, never renamed.</summary>
    string Id { get; }

    /// <summary>What Settings ▸ Assistant calls it, in Notcho's language.</summary>
    string Name { get; }

    /// <summary>What the tools let the Assistant do, for its row.</summary>
    string Description { get; }

    string Symbol { get; }

    Color Tint { get; }

    /// <summary>Whether the tools can work here now: the head has what they need and the system allows it.</summary>
    bool IsAvailable { get; }

    /// <summary>Why <see cref="IsAvailable"/> is false, for its row ("Allow Contacts in Settings ▸ Contacts"); null to say nothing.</summary>
    string? Unavailable => null;

    /// <summary>
    /// Whether its tools are given before the person has said anything in Settings ▸ Assistant. Most are (a new chip's
    /// tools start on); one that sees more than a chip's own things (the screen) or what's private (the clipboard's history) says false, and is off until switched on.
    /// </summary>
    bool OnByDefault => true;

    /// <summary>Whether some of its tools change things (create, update, delete), which the person allows separately.</summary>
    bool HasWriteTools { get; }

    /// <summary>A few sentences added to the system prompt while its tools are given: when to use them, what to confirm first.</summary>
    string? Instructions => null;

    /// <summary>
    /// A sentence added to the system prompt while its tools are switched off in Settings ▸ Assistant, saying where the
    /// person switches them on, so the model can tell them when they ask for what the tools do rather than say it can't;
    /// null to say nothing, as most sources do (and any the head can't run). While they're switched on but not
    /// available, the model is told <see cref="Unavailable"/> instead.
    /// </summary>
    string? WhenOff => null;

    /// <summary>The tools: those that only read, and those that change things too when <paramref name="write"/> is true.</summary>
    IEnumerable<AITool> GetTools(bool write);

    /// <summary>
    /// Every tool <see cref="GetTools"/> can give, as Settings ▸ Assistant ▸ Tools lists it: a name in the person's own
    /// words and a line on what it does, in Notcho's language, and whether it changes things. Settings gives each one a
    /// choice (Allowed, Ask first or Never). A source that says nothing has its tools listed by their own names and
    /// descriptions, so nothing breaks; every source in Notcho describes its own.
    /// </summary>
    IReadOnlyList<AiToolInfo> Describe() => [];
}

/// <summary>
/// What the person lets the Assistant do with one of its tools, picked in Settings ▸ Assistant ▸ Tools. Stored by name:
/// never renamed.
/// </summary>
public enum AiToolChoice
{
    /// <summary>The tool runs whenever the model calls it, as every tool did before there was a choice.</summary>
    Allowed,
    /// <summary>The person is asked in the conversation before each call runs, and the model is told when they say no.</summary>
    AskFirst,
    /// <summary>The tool is never given to the model (for a part of a tool, the tool refuses it, even named).</summary>
    Never
}

/// <summary>
/// One of a source's tools as Settings lists it (see <see cref="IAiToolSource.Describe"/>).
/// </summary>
/// <param name="Name">The tool's own name, which its choice is stored by: unique across chips, never renamed.</param>
/// <param name="Title">What Settings calls it, in the person's words ("Stop a process").</param>
/// <param name="Description">One line on what it does for the person.</param>
/// <param name="Writes">Whether it changes things: given only with the source's Allow changes on.</param>
public sealed record AiToolInfo(string Name, string Title, string Description, bool Writes)
{
    /// <summary>Its choice before the person picks one: Allowed for nearly every tool; Ask first for one that can do harm (stopping a process).</summary>
    public AiToolChoice Default { get; init; } = AiToolChoice.Allowed;

    /// <summary>
    /// Parts of the tool chosen one by one (every Deck action under <c>run_action</c>), asked for as Settings draws them, so
    /// a list that changes is always current; null for a tool that's one thing.
    /// </summary>
    public Func<IReadOnlyList<AiToolPart>>? Parts { get; init; }

    /// <summary>Which of its <see cref="Parts"/> a call is for, read from the call's arguments; null when it names none of them.</summary>
    public Func<AIFunctionArguments, AiToolPart?>? PartOf { get; init; }
}

/// <summary>Why a part of a tool can't have a choice, or what its choice is limited to.</summary>
public enum AiToolPartRule
{
    /// <summary>Its choice is the person's.</summary>
    None,
    /// <summary>The model may only stop it once the person has started it (the camera bubble): its choice is for stopping.</summary>
    OnlyToStop,
    /// <summary>Only the person's own press does it, never the model (recording a meeting): no choice.</summary>
    PersonOnly,
    /// <summary>The Assistant does it with a tool of its own (<see cref="AiToolPart.OwnTool"/>), whose choice is the one that counts.</summary>
    OwnTool,
    /// <summary>It needs what only a key's editor gives (a script, an address, a file), so the model can't do it: no choice.</summary>
    OnAKey
}

/// <summary>One part of a tool that has its own choice in Settings (a Deck action under <c>run_action</c>).</summary>
/// <param name="Id">Stored with its tool's name: never renamed (a Deck action's id).</param>
/// <param name="Title">What Settings calls it.</param>
/// <param name="Group">The heading Settings lists it under, in the order the parts come.</param>
public sealed record AiToolPart(string Id, string Title, string Group)
{
    public AiToolChoice Default { get; init; } = AiToolChoice.Allowed;

    public AiToolPartRule Rule { get; init; }

    /// <summary>With <see cref="AiToolPartRule.OwnTool"/>, the name of the tool that does it.</summary>
    public string? OwnTool { get; init; }

    /// <summary>Whether the person has no choice to make for it.</summary>
    public bool IsLocked => this.Rule is AiToolPartRule.PersonOnly or AiToolPartRule.OwnTool or AiToolPartRule.OnAKey;
}

/// <summary>
/// The person's choices for the Assistant's tools, as a source sees them: the Assistant's, taken as
/// <c>IEnumerable&lt;IAiToolChoices&gt;</c> by a source whose tool has parts (the Deck's actions), so it can leave out
/// and refuse a part that's Never and mark one that asks first. A source never asks the person itself: the Assistant does.
/// </summary>
public interface IAiToolChoices
{
    /// <summary>The choice for a tool, or for one of its parts when <paramref name="part"/> is given; <paramref name="fallback"/> when none was made.</summary>
    AiToolChoice ChoiceOf(string tool, string? part, AiToolChoice fallback);
}

public static class AiToolsChipBuilderExtensions
{
    /// <summary>Tools this chip offers the Assistant (see <see cref="IAiToolSource"/>), switched on and off in Settings ▸ Assistant.</summary>
    public static ChipBuilder AiTools<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, IAiToolSource
    {
        chip.Services.AddSingleton<IAiToolSource, T>();
        return chip;
    }
}
