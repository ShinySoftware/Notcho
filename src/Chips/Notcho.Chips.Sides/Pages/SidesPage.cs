using System.Globalization;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Sides: which edges have a side, what each holds, the lip and the rest that opens it, the displays and the
/// shortcuts. Switches and choices act at once; there's nothing to type.
/// </summary>
sealed class SidesPage(SidesSettings settings, SideNotches sides, Notcho.Services.Deck.IPressBindings presses, Notcho.Pages.SidesPageLocalized l) : ChipSettingsPage
{
    /// <summary>Where along the edge a lip can be put: near the top, the middle, near the bottom.</summary>
    static readonly IReadOnlyList<double> Places = [0.2, 0.5, 0.8];

    SettingsPageHost page = null!;

    public override string Id => SideNotches.SidesPageId;
    public override string Title => l.Sides;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override int Order => 15;
    public override string? Symbol => "sidebar.left";
    public override bool IsShown => sides.IsSupported;

    // Nothing here is typed: it shows in the panel wherever the panel shows Settings.
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        var displays = sides.Displays;
        var on = settings.SideNotchEdges;
        sections.Add(this.EdgesSection(displays, on));
        if (on.Count > 0)
        {
            sections.Add(this.HoldsSection(on));
            sections.Add(this.LipSection(displays, on));
            sections.Add(this.HereSection(page));
        }
        if (displays.Count > 1)
            sections.Add(this.DisplaysSection(displays));
        if (sides.CanWatchKeys)
            sections.Add(this.KeysSection());
    }

    /// <summary>The displays the sides are on: those picked, or the primary one alone.</summary>
    IReadOnlyList<SideDisplay> Picked(IReadOnlyList<SideDisplay> displays)
    {
        var picked = displays.Where(d => settings.SideNotchDisplays.Contains(d.Id)).ToList();
        return picked.Count > 0 ? picked : displays.Where(d => d.IsPrimary).Take(1).ToList();
    }

    TableSection EdgesSection(IReadOnlyList<SideDisplay> displays, IReadOnlyList<NotchSide> on)
    {
        var picked = this.Picked(displays);
        var offered = picked.SelectMany(d => SideEdge.Offered(displays, d)).ToHashSet();
        var notes = new List<string> { l.EdgesFooter };
        if (!offered.Contains(NotchSide.Left))
            notes.Add(l.LeftTaken);
        if (!offered.Contains(NotchSide.Right))
            notes.Add(l.RightTaken);
        var section = Section(l.Edges, String.Join(" ", notes));
        section.Cells.Add(Switch(l.Left, "sidebar.left", Ui.Teal, on.Contains(NotchSide.Left), v => this.SetEdge(NotchSide.Left, v)));
        section.Cells.Add(Switch(l.Right, "sidebar.right", Ui.Teal, on.Contains(NotchSide.Right), v => this.SetEdge(NotchSide.Right, v)));
        return section;
    }

    void SetEdge(NotchSide side, bool value)
    {
        settings.SetEdge(side, value);
        Usage.Action("sides.edge", ("side", side.ToString()), ("on", value ? "true" : "false"));
        this.page.RebuildPage();
    }

    /// <summary>What each edge that's on holds, from what the chips offer.</summary>
    TableSection HoldsSection(IReadOnlyList<NotchSide> on)
    {
        var shelves = sides.Shelves.Select(s => (s.Id, s.Name)).ToList();
        var section = Section(l.Holds, shelves.Count == 0 ? l.NothingOffered : l.HoldsFooter);
        if (shelves.Count == 0)
            return section;
        foreach (var side in new[] { NotchSide.Left, NotchSide.Right }.Where(on.Contains))
        {
            var current = settings.Shelf(side);
            var value = shelves.Any(s => s.Id == current) ? current : shelves[0].Id;
            var split = settings.IsSplit(side);
            var symbol = side == NotchSide.Left ? "sidebar.left" : "sidebar.right";
            section.Cells.Add(ChoiceCell(split ? (side == NotchSide.Left ? l.LeftTop : l.RightTop) : (side == NotchSide.Left ? l.Left : l.Right), symbol, Ui.Blue, shelves, value, v => settings.SetShelf(side, v)));
            // A second shelf in the lip's bottom half, or none, the edge holding the one.
            var bottom = settings.Shelf(side, SideHalf.Bottom);
            var seconds = new[] { ("", l.NoSecond) }.Concat(shelves).ToList();
            section.Cells.Add(ChoiceCell(side == NotchSide.Left ? l.LeftBottom : l.RightBottom, symbol, Ui.Indigo, seconds, seconds.Any(s => s.Item1 == bottom) ? bottom : "", v => settings.SetShelf(side, SideHalf.Bottom, v)));
        }
        return section;
    }

    TableSection LipSection(IReadOnlyList<SideDisplay> displays, IReadOnlyList<NotchSide> on)
    {
        var section = Section(l.Lip, l.LipFooter);
        section.Cells.Add(Switch(l.ShowLip, "capsule.portrait.fill", Ui.Purple, settings.SideNotchLip, v => settings.SideNotchLip = v));
        var rests = SideEdge.Rests.Select(ms => (ms, l.SecondsFormat((ms / 1000.0).ToString("0.#", CultureInfo.CurrentCulture)))).ToList();
        var rest = rests.Any(r => r.ms == settings.SideNotchRest) ? settings.SideNotchRest : SideEdge.DefaultRest;
        section.Cells.Add(ChoiceCell(l.Rest, "timer", Ui.Orange, rests, rest, v => settings.SideNotchRest = v));

        // The side's look, the panel's to start with; Clear and Frosted only where the head blurs, Liquid Glass where it has it.
        var frost = Ui.Platform.CanFrost;
        var liquid = Ui.Platform.CanLiquidGlass;
        var looks = new List<(string, string)> { ("", l.LookPanel), (nameof(NotchFillKind.Black), l.LookSolid) };
        if (frost)
        {
            looks.Add((nameof(NotchFillKind.Clear), l.LookClear));
            looks.Add((nameof(NotchFillKind.Glass), l.LookFrosted));
        }
        looks.Add((nameof(NotchFillKind.Smoke), l.LookSmoke));
        looks.Add((nameof(NotchFillKind.Paper), l.LookPaper));
        if (liquid)
            looks.Add((nameof(NotchFillKind.LiquidGlass), l.LookLiquid));
        var look = looks.Any(x => x.Item1 == settings.SideNotchLook) ? settings.SideNotchLook : "";
        section.Cells.Add(ChoiceCell(l.Look, "paintbrush.fill", Ui.Pink, looks, look, v => settings.SideNotchLook = v));

        // Where the lip sits, the same on every display it's on; kept per display, so a new one starts centred.
        var picked = this.Picked(displays);
        List<(double, string)> places = [(Places[0], l.Top), (Places[1], l.Middle), (Places[2], l.Bottom)];
        foreach (var side in new[] { NotchSide.Left, NotchSide.Right }.Where(on.Contains))
        {
            var now = picked.Select(d => settings.Place(d.Id, side)).FirstOrDefault(0.5);
            var nearest = Places.MinBy(p => Math.Abs(p - now));
            section.Cells.Add(ChoiceCell(side == NotchSide.Left ? l.LeftPlace : l.RightPlace, "arrow.up.and.down", Ui.Teal, places, nearest, v =>
            {
                foreach (var display in picked)
                    settings.SetPlace(display.Id, side, v);
            }));
        }
        return section;
    }

    /// <summary>A switch per display, as the top notch's are picked; none picked is the primary alone.</summary>
    TableSection DisplaysSection(IReadOnlyList<SideDisplay> displays)
    {
        var section = Section(l.Displays, l.DisplaysFooter);
        var picked = this.Picked(displays).Select(d => d.Id).ToHashSet();
        foreach (var display in displays)
        {
            section.Cells.Add(Switch(display.Name, "display", Ui.Indigo, picked.Contains(display.Id), v =>
            {
                var now = this.Picked(sides.Displays).Select(d => d.Id).ToHashSet();
                if (v)
                    now.Add(display.Id);
                else
                    now.Remove(display.Id);
                settings.SideNotchDisplays = now.ToList();
                this.page.RebuildPage();
            }));
        }
        return section;
    }

    /// <summary>The key tapped at an edge to open its side at once: a binding of the side's own action, kept where every key is.</summary>
    TableSection HereSection(SettingsPageHost page)
    {
        var section = Section(l.Here, l.HereFooter);
        section.Cells.Add(KeysRow.Picker(presses, l.HereKey, SidesDeckActions.HereId, page.RebuildPage, held: true, tint: Ui.Teal));
        return section;
    }

    /// <summary>A shortcut for each side from any app, none to start with, never one another feature has.</summary>
    TableSection KeysSection()
    {
        var section = Section(l.Keys, l.KeysFooter);
        section.Cells.Add(this.KeyCell(l.Left, SidesSettings.LeftKeyChoices, SideNotches.LeftKeyOwner, settings.SideNotchLeftKey, v => settings.SideNotchLeftKey = v));
        section.Cells.Add(this.KeyCell(l.Right, SidesSettings.RightKeyChoices, SideNotches.RightKeyOwner, settings.SideNotchRightKey, v => settings.SideNotchRightKey = v));
        return section;
    }

    Shiny.Maui.Controls.Cells.CustomCell KeyCell(string title, IReadOnlyList<string> offered, string owner, string current, Action<string> picked)
    {
        var mac = OperatingSystem.IsMacOS();
        List<(string Value, string Text)> choices = [("", l.NoKey)];
        choices.AddRange(offered
            .Where(k => k == current || !sides.KeyTaken(k, owner))
            .Select(k => (k, KeyShortcuts.Parse(k) is { } shortcut ? KeyShortcuts.Label(shortcut, mac) : k)));
        return ChoiceCell(title, "keyboard", Ui.Purple, choices, choices.Any(c => c.Value == current) ? current : "", picked);
    }
}
