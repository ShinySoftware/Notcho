using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>Settings ▸ Menu bar, Dock and folders: the readings over the menu bar's icons, a Dock app's windows, dropping into any folder, and how long a rest is.</summary>
sealed class HoverPage(HoverSettings settings, HoverService hover, Notcho.Pages.HoverPageLocalized l) : ChipSettingsPage
{
    public const string PageId = "Hover";

    public override string Id => PageId;
    public override string Title => l.Title;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override int Order => 16;
    public override string? Symbol => "menubar.dock.rectangle";
    public override bool IsShown => hover.IsSupported;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var top = Section(l.Title, l.Footer);
        if (!hover.IsTrusted)
            top.Cells.Add(Button(l.Allow, hover.RequestTrust));
        if (hover.HasMenuBarAndDock)
        {
            top.Cells.Add(Switch(l.MenuBar, "menubar.rectangle", Ui.Blue, settings.HoverMenuBar, on => settings.HoverMenuBar = on));
            top.Cells.Add(Switch(l.Dock, "dock.rectangle", Ui.Blue, settings.HoverDock, on => settings.HoverDock = on));
        }
        top.Cells.Add(Switch(l.Folders, "folder", Ui.Blue, settings.HoverFolders, on => settings.HoverFolders = on));
        top.Cells.Add(StepperCell(l.Rest, "timer", Ui.Blue, settings.HoverRest, 200, 2000, 100, l.Milliseconds, v => settings.HoverRest = v));
        sections.Add(top);
    }
}
