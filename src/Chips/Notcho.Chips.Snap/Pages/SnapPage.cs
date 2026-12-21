using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Snap in Settings: Accessibility while it isn't allowed, the shortcuts (on or off, the modifiers they're all held
/// with, and each layout's key, picked from those nobody else has), dragging (the key held, and title bars where the head
/// can follow them), and the room between windows.
/// </summary>
sealed class SnapPage : ChipSettingsPage
{
    readonly SnapService snap;
    readonly SnapPageLocalized l;
    readonly SnapNamesLocalized names;
    SettingsPageHost page = null!;
    /// <summary>The layout whose key is being picked, its keys shown beneath it; only one at a time, so the page stays short.</summary>
    SnapLayout? editing;

    public SnapPage(SnapService snap, SnapPageLocalized l, SnapNamesLocalized names)
    {
        this.snap = snap;
        this.l = l;
        this.names = names;
    }

    public override string Id => SnapService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override bool ShowsInPanel => true;
    public override int Order => 98;
    public override bool IsShown => this.snap.IsSupported;

    // Accessibility may have been allowed since: the system says nothing when it is.
    public override void Appearing(SettingsPageHost page) => this.snap.Follow();

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        if (!this.snap.IsTrusted)
            sections.Add(this.AccessSection());
        if (this.snap.HasKeys)
            sections.Add(this.ShortcutsSection());
        sections.Add(this.DragSection());
        sections.Add(this.GapSection());
    }

    /// <summary>Why Accessibility is needed, and the way to allow it.</summary>
    TableSection AccessSection()
    {
        var section = Section(this.l.AccessTitle, null);
        section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
        section.Cells.Add(Button(this.l.AllowAccess, () =>
        {
            this.snap.RequestTrust();
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
            {
                this.snap.Follow();
                this.page.RebuildPage();
            });
        }));
        return section;
    }

    /// <summary>The shortcuts: on or off, then while on the modifiers held with them all, and a row for each layout.</summary>
    TableSection ShortcutsSection()
    {
        var mac = OperatingSystem.IsMacOS();
        var section = Section(this.l.ShortcutsTitle, this.l.ShortcutsFooter);
        section.Cells.Add(Switch(this.l.On, "keyboard", Ui.Blue, this.snap.KeysOn, on => this.Changed(() => this.snap.SetKeysOn(on))));
        if (!this.snap.KeysOn)
            return section;

        var modifiers = SnapService.ModifierChoices.Select(m => (m, KeyShortcuts.Label(m, mac))).ToList();
        section.Cells.Add(ChoiceCell(this.l.Hold, "keyboard", Ui.Blue, modifiers, this.snap.Modifiers, m => this.Changed(() => this.snap.SetModifiers(m))));
        foreach (var layout in SnapGeometry.All)
            this.AddShortcut(section, layout, mac);
        return section;
    }

    /// <summary>
    /// A layout's row with its shortcut; clicked, the keys it can have beneath it (None, then every key no other layout or
    /// feature has with these modifiers), and a warning when the one it has is another feature's.
    /// </summary>
    void AddShortcut(TableSection section, SnapLayout layout, bool mac)
    {
        var name = SnapNames.Of(layout, this.names);
        var current = this.snap.ShortcutFor(layout);
        section.Cells.Add(new CommandCell
        {
            Title = name,
            ValueText = current is { } shortcut ? KeyShortcuts.Label(shortcut, mac) : this.l.KeyOff,
            Command = new Command(() => this.Changed(() => this.editing = this.editing == layout ? null : layout))
        });

        var taken = this.snap.TakenFrom(layout);
        if (current != null && taken.Contains(KeyShortcuts.Format(current)))
            section.Cells.Add(new LabelCell { Title = this.l.TakenFormat(KeyShortcuts.Label(current, mac)), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
        if (this.editing != layout)
            return;

        var held = this.snap.Modifiers;
        var chips = KeyShortcuts.Keys
            .Select(k => new KeyStroke(held, k))
            .Where(s => s == current || !taken.Contains(KeyShortcuts.Format(s)))
            .Select(s => Chip(KeyShortcuts.Label(s, mac), () => this.Picked(layout, s), s == current, Ui.Blue))
            .Prepend(Chip(this.l.KeyOff, () => this.Picked(layout, null), current == null, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.KeyForFormat(name), ChipRows(chips)));
    }

    /// <summary>A key picked for a layout: kept, and the keys folded away again.</summary>
    void Picked(SnapLayout layout, KeyStroke? shortcut) => this.Changed(() =>
    {
        this.snap.SetShortcut(layout, shortcut);
        this.editing = null;
    });

    /// <summary>The key held to drag a window from anywhere in it, title bars where they can be followed, and whether it's working.</summary>
    TableSection DragSection()
    {
        var mac = OperatingSystem.IsMacOS();
        var section = Section(this.l.DragTitle, this.snap.CanFollowTitleBars ? this.l.DragFooter : this.l.DragFooterOwnSnap);
        List<(SnapDragKey, string)> keys =
        [
            (SnapDragKey.Off, this.l.DragOff),
            (SnapDragKey.Option, KeyShortcuts.Label(KeyStrokeModifiers.Option, mac)),
            (SnapDragKey.ControlOption, KeyShortcuts.Label(KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, mac))
        ];
        section.Cells.Add(ChoiceCell(this.l.DragKey, "cursorarrow", Ui.Blue, keys, this.snap.DragKey, k => this.Changed(() => this.snap.SetDragKey(k))));
        if (this.snap.CanFollowTitleBars)
            section.Cells.Add(Switch(this.l.TitleBars, "macwindow", Ui.Blue, this.snap.TitleBarsOn, on => this.Changed(() => this.snap.SetTitleBars(on))));
        if (this.snap.WantsDrags && !this.snap.IsFollowingDrags)
            section.Cells.Add(new LabelCell { Title = this.l.DragsNotFollowed, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
        return section;
    }

    /// <summary>The room between windows and round the edges.</summary>
    TableSection GapSection()
    {
        var section = Section(this.l.GapTitle, this.l.GapFooter);
        section.Cells.Add(StepperCell(this.l.Gap, "arrow.left.and.right", Ui.Blue, this.snap.GapPoints, 0, SnapGeometry.MaxGap, 2, this.l.Points, this.snap.SetGap));
        return section;
    }

    /// <summary>A change that adds, removes or reshapes cells: the page is built again after it.</summary>
    void Changed(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
