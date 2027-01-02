using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Services;

/// <summary>The words Draw's actions are listed with: empty for the ones its own keys press, which nobody sees.</summary>
public sealed record DrawActionWords(string Group, string Tool, string ToolParameter, string Clear, Func<DrawToolEntry, string> ToolName)
{
    /// <summary>For Draw's own keys: the actions aren't listed, so they need no words.</summary>
    public static readonly DrawActionWords None = new("", "", "", "", _ => "");
}

/// <summary>
/// Draw's actions: <c>draw.tool</c>, one action for every tool by its <c>tool</c> parameter (its id), held or pressed as
/// its kind is (<see cref="DrawService.PressStyleOf"/>), and <c>draw.clear</c>. Made here for both the Deck's list
/// (<see cref="DrawDeckActions"/>, with words) and the tools' own keys, which press the same actions through a
/// <see cref="DeckPress"/> each, so a key, a Deck key and later any other trigger do the same thing. Ids are saved in deck
/// layouts: never renamed.
/// </summary>
public static class DrawActions
{
    public const string ToolId = "draw.tool";
    public const string ClearId = "draw.clear";
    /// <summary>The tool's id, in a <c>draw.tool</c> key's parameters.</summary>
    public const string ToolParameter = "tool";

    /// <summary>The key a tool's own trigger presses <c>draw.tool</c> with.</summary>
    public static DeckKey KeyFor(string toolId) => new()
    {
        Id = DrawService.KeyOwner(toolId),
        ActionId = ToolId,
        Parameters = new Dictionary<string, string> { [ToolParameter] = toolId }
    };

    /// <summary>The key Clear's own trigger presses <c>draw.clear</c> with.</summary>
    public static readonly DeckKey ClearKey = new() { Id = DrawService.ClearOwner, ActionId = ClearId };

    /// <summary>The tool a key names; the first tool (<c>pen</c>) when it names none.</summary>
    public static string ToolOf(DeckKey key) => key.Parameter(ToolParameter) ?? DrawToolEntry.Defaults[0].Id;

    public static DeckAction Tool(DrawService draw, DrawActionWords words) => new()
    {
        Id = ToolId,
        Name = words.Tool,
        Group = words.Group,
        Look = Look("edit", "edit", Red, stateful: true),
        Parameters =
        [
            new DeckParameter(ToolParameter, words.ToolParameter, DeckParameterKind.Choice, DrawToolEntry.Defaults[0].Id)
            {
                Choices = () => [.. draw.ToolsOn.Select(t => new DeckChoice(t.Id, words.ToolName(t)))]
            }
        ],
        Available = () => draw.IsSupported,
        // A tool that's off keeps its key, unwatched, so it types as it always did.
        Pressable = key => draw.ToolsOn.Any(t => t.Id == ToolOf(key)),
        Run = (key, _) => Done(() => draw.Press(ToolOf(key))),
        PressStyle = key => draw.Find(ToolOf(key)) is { } tool ? DrawService.PressStyleOf(tool.Type) : DeckPressStyle.Tap,
        Toggles = key => draw.Find(ToolOf(key)) is { LeavesNothing: true, Toggles: true },
        Hold = (key, _) => draw.HoldAsync(ToolOf(key)),
        Pin = (_, pinned) => Done(() => draw.Pin(pinned)),
        Escape = _ => Done(draw.Escape),
        State = key =>
        {
            var on = draw.Active == ToolOf(key);
            return new DeckActionState(on) { IsPinned = on && draw.IsPinned };
        },
        Describe = key => draw.Find(ToolOf(key)) is { } tool ? words.ToolName(tool) : words.Tool,
        // A tool's button is its own symbol in its own colour, and clears the panel away before it draws.
        Button = key => draw.Find(ToolOf(key)) is { } tool ? new ActionButton(DrawTab.Symbol(tool.Type), tool.Colour) : null,
        FoldsPanel = true
    };

    public static DeckAction Clear(DrawService draw, DrawActionWords words) => new()
    {
        Id = ClearId,
        Name = words.Clear,
        Group = words.Group,
        Look = Look("x-circle", null, Red),
        Available = () => draw.IsSupported,
        Pressable = _ => draw.ClearOn,
        Run = (_, _) => Done(draw.Clear),
        Button = _ => new ActionButton("trash", Ui.Red),
        // Esc takes away what's drawn once nothing is drawing, as it does from Clear's own key.
        Escape = _ => Done(draw.Escape),
        Describe = _ => words.Clear
    };

    /// <summary>A kind's name, as the tab and the quick tools say it.</summary>
    internal static string KindName(DrawTool tool, DrawTabLocalized l) => tool switch
    {
        DrawTool.Arrow => l.Arrow,
        DrawTool.Pen => l.Pen,
        DrawTool.Circle => l.Circle,
        DrawTool.Spotlight => l.Spotlight,
        DrawTool.Magnifier => l.Magnifier,
        DrawTool.Laser => l.Laser,
        DrawTool.Ruler => l.Ruler,
        DrawTool.Locate => l.Locate,
        DrawTool.Highlighter => l.Highlighter,
        DrawTool.Steps => l.Steps,
        DrawTool.Blur => l.Blur,
        DrawTool.Text => l.Text,
        DrawTool.Confetti => l.Confetti,
        DrawTool.Nachos => l.Nachos,
        DrawTool.Fireworks => l.Fireworks,
        _ => l.Rectangle
    };
}
