using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Draw: arrows, freehand lines, circles and rectangles drawn on the screen while presenting, with the person's own tools
/// (several of a kind, each with its colour, line, key and how long its drawings stay) from their keys or the tab's
/// buttons, and Clear. macOS and Windows.
/// </summary>
public sealed class DrawChip : NotchoChip
{
    public override string Id => "draw";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddDrawChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DrawSettings>();
        chip.GuideStep(DrawGuide.Drew, GuideGoals.Present, s => s
            .Order(10)
            .Title<DrawChipLocalized>(l => l.GuideDraw)
            .Detail<DrawChipLocalized>(l => l.GuideDrawDetail)
            .AvailableWhen(sp => sp.GetRequiredService<DrawService>().IsSupported)
            .DoItSettings<DrawChipLocalized>(l => l.GuideChooseTool, DrawService.TabId));
        chip.Tab((sp, host) => new DrawTab(sp.GetRequiredService<DrawService>(), host, sp.GetRequiredService<DrawTabLocalized>()), t =>
        {
            t.Id = DrawService.TabId;
            t.Symbol = "scribble.variable";
            t.Name = sp => sp.GetRequiredService<DrawChipLocalized>().Draw;
            t.Keywords = sp => sp.GetRequiredService<DrawChipLocalized>().DrawKeywords;
            t.About = sp => sp.GetRequiredService<DrawChipLocalized>().DrawAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 8;
            t.IsAvailable = sp => sp.GetRequiredService<DrawService>().IsSupported;
            t.RebuildOn<DrawService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<DrawPage>();
        chip.Lifecycle<DrawService>();
        chip.QuickTools<DrawQuickTools>();
        // draw.tool and draw.clear: what the tools' keys press, and what a Deck key can.
        chip.DeckActions<DrawDeckActions>();
        chip.PressMigration<DrawPressMigration>();
        // Where the audience view's reactions float up, without the Presentation chip knowing Draw.
        chip.Services.AddSingleton<IReactionPlayer, DrawReactions>();
        // The phone app's Draw page: drawing and pointing from a paired phone, with Draw's own tools.
        chip.DeckPage<DrawModule>();
        chip.WebGrant<DrawGrant>();
    }
}
