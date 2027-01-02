using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Snap: other apps' windows put in halves, quarters and thirds of the screen, maximised, centred, put back, or moved to
/// another display, from the tab's tiles, deck keys, a shortcut for each, or by dragging one to a display's edge or corner.
/// macOS (through Accessibility) and Windows; not Linux, where Wayland lets no app move another's windows.
/// </summary>
public sealed class SnapChip : NotchoChip
{
    public override string Id => "snap";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddSnapChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<SnapSettings>();
        chip.Tab<SnapTab>(t =>
        {
            t.Id = SnapService.TabId;
            t.Symbol = "rectangle.split.2x1";
            t.Name = sp => sp.GetRequiredService<SnapChipLocalized>().Snap;
            t.Keywords = sp => sp.GetRequiredService<SnapChipLocalized>().SnapKeywords;
            t.About = sp => sp.GetRequiredService<SnapChipLocalized>().SnapAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 5;
            t.IsAvailable = sp => sp.GetRequiredService<SnapService>().IsSupported;
            t.RebuildOn<SnapService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<SnapPage>();
        chip.DeckActions<SnapDeckActions>();
        chip.PressMigration<SnapPressMigration>();
        chip.Lifecycle<SnapService>();
    }
}
