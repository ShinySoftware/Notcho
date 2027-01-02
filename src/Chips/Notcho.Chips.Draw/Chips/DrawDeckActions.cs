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
