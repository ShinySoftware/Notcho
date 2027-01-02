using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Draw's actions in the Deck's list: every tool that's on, and Clear, where the head can draw.</summary>
sealed class DrawDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;

    public DrawDeckActions(DrawService draw, DrawDeckActionsLocalized l, DrawTabLocalized tab, DrawChipLocalized chip)
    {
        var words = new DrawActionWords(chip.Draw, l.DrawTool, l.Tool, l.DrawClear, t => draw.NameOf(t, k => DrawActions.KindName(k, tab)));
        this.actions = [DrawActions.Tool(draw, words), DrawActions.Clear(draw, words)];
        draw.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 45;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;
}

/// <summary>
/// Draw's keys (each tool's <see cref="DrawToolEntry.Key"/> in <see cref="DrawSettings.DrawTools"/>, and
/// <see cref="DrawSettings.DrawClearKey"/>) as bindings of <c>draw.tool</c> with the tool and <c>draw.clear</c>, whether the
/// tool is on or not: one that's off keeps its key, unwatched, as before.
/// </summary>
sealed class DrawPressMigration(DrawSettings settings) : IPressMigration
{
    public string ChipId => "draw";

    public IReadOnlyList<string> Settings => [nameof(DrawSettings.DrawTools), nameof(DrawSettings.DrawClearKey)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var tools = settings.Tools;
        var clear = settings.DrawClearKey;
        var moved = tools.Where(t => t.Key.Length > 0).Select(t => DrawService.ForTool(t.Id, t.Key)).ToList();
        if (clear.Length > 0)
            moved.Add(MovedBinding.ForKey(clear, DrawActions.ClearId));
        if (tools.Any(t => t.Key.Length > 0))
            settings.Tools = tools.Select(t => t with { Key = "" }).ToList();
        if (clear.Length > 0)
            settings.DrawClearKey = "";
        return moved;
    }
}
