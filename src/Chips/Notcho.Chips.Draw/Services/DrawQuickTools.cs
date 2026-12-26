using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Draw's buttons for the bar under every tab and the closed notch: each tool that's on, in its colour, lit while it's
/// drawing (a press then stops it, as the tab's buttons do), and Clear.
/// </summary>
sealed class DrawQuickTools : IQuickToolSource
{
    readonly DrawService draw;
    readonly DrawTabLocalized l;
    readonly DrawChipLocalized chip;

    public DrawQuickTools(DrawService draw, DrawTabLocalized l, DrawChipLocalized chip)
    {
        this.draw = draw;
        this.l = l;
        this.chip = chip;
        draw.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "draw";

    public string Name => this.chip.Draw;

    public int Order => 20;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.draw.IsSupported ? this.Offered().ToList() : [];

    IEnumerable<QuickTool> Offered()
    {
        foreach (var tool in this.draw.ToolsOn)
        {
            var id = tool.Id;
            var drawing = this.draw.Active == id;
            yield return new QuickTool("draw." + id, this.draw.NameOf(tool, this.KindName), DrawTab.Symbol(tool.Type), tool.Colour, fold =>
            {
                if (drawing)
                {
                    this.draw.Stop();
                    return;
                }
                // Out of the way of what's drawn on.
                fold();
                this.draw.Start(id);
            }) { IsOn = drawing };
        }
        yield return new QuickTool("draw.clear", this.l.Clear, "trash", Ui.Red, _ => this.draw.Clear());
    }

    string KindName(DrawTool tool) => tool switch
    {
        DrawTool.Arrow => this.l.Arrow,
        DrawTool.Pen => this.l.Pen,
        DrawTool.Circle => this.l.Circle,
        DrawTool.Spotlight => this.l.Spotlight,
        DrawTool.Magnifier => this.l.Magnifier,
        DrawTool.Laser => this.l.Laser,
        DrawTool.Ruler => this.l.Ruler,
        DrawTool.Locate => this.l.Locate,
        DrawTool.Highlighter => this.l.Highlighter,
        DrawTool.Steps => this.l.Steps,
        DrawTool.Blur => this.l.Blur,
        DrawTool.Text => this.l.Text,
        DrawTool.Confetti => this.l.Confetti,
        DrawTool.Nachos => this.l.Nachos,
        DrawTool.Fireworks => this.l.Fireworks,
        _ => this.l.Rectangle
    };
}
