using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.AI;

namespace Notcho.Chips;

/// <summary>
/// Tools a chip offers the Assistant: what lets the model read or change the chip's things (contacts, events) while it
/// answers. A chip registers one with <c>chip.AiTools&lt;T&gt;()</c> and never refers to the Assistant itself, so the
/// chip runs the same without it. Settings ▸ Assistant lists every source with a switch, and a second one for its
/// <see cref="HasWriteTools">writing tools</see>; a session is given the tools of the sources that are on and available
/// when it's opened.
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
