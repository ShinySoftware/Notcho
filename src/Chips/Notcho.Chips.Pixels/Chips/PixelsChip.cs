using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Pixel Pals: a little 8-bit scene (a room, a town street or a campsite) whose characters get on with their day by the
/// computer's clock, there to glance at and take your mind off things. On its tab, and on the desktop where Settings
/// puts it: a widget, a strip along the bottom of the screen or a panel floating over windows.
/// </summary>
public sealed class PixelsChip : NotchoChip
{
    public const string TabId = "Pixels";

    public override string Id => "pixels";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddPixelsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<PixelsSettings>();
        chip.Tab<PixelsTab>(t =>
        {
            t.Id = TabId;
            t.Symbol = "gamecontroller.fill";
            t.Name = sp => sp.GetRequiredService<PixelsChipLocalized>().PixelPals;
            t.Keywords = sp => sp.GetRequiredService<PixelsChipLocalized>().PixelPalsKeywords;
            t.About = sp => sp.GetRequiredService<PixelsChipLocalized>().PixelPalsAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 90;
            // It goes on the desktop its own way (Settings ▸ Pixel Pals), as a strip or a floating panel too.
            t.CanBeWidget = false;
            t.RebuildOnSettings<PixelsSettings>(nameof(PixelsSettings.PixelsTheme), nameof(PixelsSettings.PixelsPlacement));
        });
        chip.SettingsPage<PixelsPage>();
        chip.Lifecycle<PixelsWindows>(StartPhase.Late);
        chip.Lifecycle<PixelTalk>(StartPhase.Late);
    }
}
