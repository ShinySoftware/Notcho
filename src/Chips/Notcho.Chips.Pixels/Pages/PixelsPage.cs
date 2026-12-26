using Notcho.Chips;
using Notcho.Pixels;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>Pixel Pals' page: which scene, where it sits on the desktop, and how big its pixels are there.</summary>
sealed class PixelsPage : ChipSettingsPage
{
    readonly PixelsSettings settings;
    readonly PixelsWindows windows;
    readonly PixelsPageLocalized l;
    SettingsPageHost page = null!;

    public PixelsPage(PixelsSettings settings, PixelsWindows windows, PixelsPageLocalized l)
    {
        this.settings = settings;
        this.windows = windows;
        this.l = l;
    }

    public override string Id => PixelsChip.TabId;
    public override string Title => this.l.PixelPals;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override bool ShowsInPanel => true;
    public override int Order => 90;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.SceneSection());
        sections.Add(this.SpeechSection());
        sections.Add(this.DesktopSection());
    }

    TableSection SceneSection()
    {
        var section = Section(this.l.Scene, this.l.SceneFooter);
        View Theme(string name, PixelTheme theme, string symbol) => Chip(name, () => this.Set(() => this.settings.PixelsTheme = theme), PixelsSettings.Showing(this.settings.PixelsTheme, DateTime.Now) == theme, Ui.Green, symbol);
        List<View> themes =
        [
            Theme(this.l.Notcho, PixelTheme.Notcho, "music.note"),
            Theme(this.l.Room, PixelTheme.Room, "house.fill"),
            Theme(this.l.Town, PixelTheme.Town, "map.fill"),
            Theme(this.l.Camp, PixelTheme.Camp, "moon.stars.fill"),
            Theme(this.l.Starship, PixelTheme.Starship, "display"),
            Theme(this.l.Hangar, PixelTheme.Hangar, "globe")
        ];
        // Christmas comes out for December only.
        if (PixelsSettings.IsOffered(PixelTheme.Christmas, DateTime.Now))
            themes.Add(Theme(this.l.Christmas, PixelTheme.Christmas, "star.fill"));
        section.Cells.Add(Captioned(this.l.Theme, ChipRows(themes)));
        return section;
    }

    TableSection SpeechSection()
    {
        var section = Section(this.l.Speech, this.l.SpeechFooter);
        section.Cells.Add(Switch(this.l.Chatter, "text.bubble", Ui.Teal, this.settings.PixelsChatter, on => this.settings.PixelsChatter = on));
        section.Cells.Add(Switch(this.l.Mentions, "bell.fill", Ui.Orange, this.settings.PixelsMentions, on => this.settings.PixelsMentions = on));
        return section;
    }

    TableSection DesktopSection()
    {
        if (!this.windows.IsSupported)
            return Section(this.l.OnTheDesktop, this.l.NotOnThisComputer);

        var section = Section(this.l.OnTheDesktop, this.l.DesktopFooter);
        View Place(string name, PixelPlacement placement, string symbol) => Chip(name, () => this.Set(() => this.settings.PixelsPlacement = placement), this.settings.PixelsPlacement == placement, Ui.Blue, symbol);
        section.Cells.Add(Captioned(this.l.Placement, ChipRows(
        [
            Place(this.l.Off, PixelPlacement.Off, "xmark"),
            Place(this.l.Widget, PixelPlacement.Widget, "square.grid.2x2.fill"),
            Place(this.l.Strip, PixelPlacement.Strip, "dock.rectangle"),
            Place(this.l.Panel, PixelPlacement.Panel, "macwindow")
        ])));
        View SizeChip(string name, PixelSize size) => Chip(name, () => this.Set(() => this.settings.PixelsSize = size), this.settings.PixelsSize == size, Ui.Blue);
        section.Cells.Add(Captioned(this.l.Size, ChipRows(
        [
            SizeChip(this.l.Small, PixelSize.Small),
            SizeChip(this.l.Medium, PixelSize.Medium),
            SizeChip(this.l.Large, PixelSize.Large)
        ])));
        return section;
    }

    /// <summary>A chip acts at once, then the page shows it picked.</summary>
    void Set(Action change)
    {
        change();
        this.page.Rebuild(true);
    }
}
