using Notcho.Views;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Keyboard and Mouse: where each of the other computers is, as a picture to drag them about in; what it takes
/// to cross; ⌘ and Ctrl per computer; and the keys. Which computers it works with is each one's switch in Settings ▸
/// Computers, which this page sends people to when none is on.
/// </summary>
sealed class KvmPage : ChipSettingsPage
{
    /// <summary>A computer whose displays aren't known yet is drawn at a laptop's size until they are.</summary>
    static readonly Size Unknown = new(1440, 900);

    /// <summary>The shortcuts offered for each key: ⌃⌥⌘ and a key, as Settings ▸ Snap offers them.</summary>
    static readonly string[] HomeChoices = ["Control+Option+Command+H", "Control+Option+Command+Return", "Control+Option+Command+Home"];
    static readonly string[] NextChoices = ["Control+Option+Command+Right", "Control+Option+Command+N", "Control+Option+Command+Space"];
    static readonly string[] LockChoices = ["Control+Option+Command+L", "Control+Option+Command+K", "Control+Option+Command+End"];

    readonly KvmService kvm;
    readonly KvmSettings settings;
    readonly INotchoPairing pairing;
    readonly IEnumerable<IChipPermission> permissions;
    readonly KvmPageLocalized l;

    public KvmPage(KvmService kvm, KvmSettings settings, INotchoPairing pairing, IEnumerable<IChipPermission> permissions, KvmPageLocalized l)
    {
        this.kvm = kvm;
        this.settings = settings;
        this.pairing = pairing;
        this.permissions = permissions;
        this.l = l;
    }

    public override string Id => KvmService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Computers;
    public override int Order => 15;
    public override string? Symbol => "keyboard";
    public override bool IsShown => this.kvm.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var mine = this.permissions.OfType<KvmPermission>().Where(p => p.IsSupported && !p.IsAuthorized).ToList();
        if (mine.Count > 0)
            sections.Add(PermissionsSection(mine, this.l.PermissionFooter, () => page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), page.RebuildPage)));

        var computers = this.kvm.Computers;
        if (computers.Count == 0)
        {
            sections.Add(this.NoneSection(page));
            return;
        }
        sections.Add(this.ArrangementSection(computers, page));
        sections.Add(this.ComputersSection(computers, page));
        sections.Add(this.CrossingSection());
        sections.Add(this.CarriedSection(page));
        sections.Add(this.KeysSection());
    }

    TableSection NoneSection(SettingsPageHost page)
    {
        var section = Section(this.l.ComputersTitle, this.l.NoneFooter);
        section.Cells.Add(new LabelCell { Title = this.l.NoneTitle, Description = this.l.None, IconSource = Ui.SymbolSource("laptopcomputer", 16, Ui.Blue), IsSelectable = false });
        section.Cells.Add(Button(this.l.OpenComputers, () => page.ShowPage(ComputersLibrary.PageId)));
        return section;
    }

    /// <summary>The picture: this computer and the others, dragged where they are on the desk.</summary>
    TableSection ArrangementSection(IReadOnlyList<NotchoComputer> computers, SettingsPageHost page)
    {
        var section = Section(this.l.ArrangementTitle, this.kvm.CanDrive ? this.l.ArrangementFooter : this.l.CantDriveFooter);
        var places = this.kvm.Placements;
        var tiles = computers.Select(c => this.TileOf(c, places)).ToList();
        var picture = new KvmArrangement(this.kvm.OwnScreens, tiles, CellContentWidth, this.pairing.Name, (id, place) =>
        {
            this.kvm.Place(id, place);
            page.RebuildPage();
        });
        section.Cells.Add(Captioned(this.l.ArrangementCaption, picture));
        return section;
    }

    KvmArrangement.Tile TileOf(NotchoComputer computer, IReadOnlyList<KvmPlacement> places)
    {
        var known = this.kvm.ScreensOf(computer.Id);
        var size = known is { } k && k.Screens.Displays.Count > 0 ? k.Screens.BoundsInPoints.Size : Unknown;
        return new KvmArrangement.Tile(computer.Id, computer.Name, size, places.FirstOrDefault(p => p.ComputerId == computer.Id), known != null);
    }

    /// <summary>Each computer: its side (the picture's choice without dragging), ⌘ and Ctrl, and whether its clipboard is shared.</summary>
    TableSection ComputersSection(IReadOnlyList<NotchoComputer> computers, SettingsPageHost page)
    {
        var section = Section(this.l.ComputersTitle, this.l.ComputersFooter);
        var places = this.kvm.Placements;
        foreach (var computer in computers)
        {
            var place = places.FirstOrDefault(p => p.ComputerId == computer.Id);
            var size = this.kvm.ScreensOf(computer.Id)?.Screens.BoundsInPoints.Size ?? Unknown;
            List<(KvmEdge? Value, string Text)> sides =
            [
                (null, this.l.Nowhere),
                (KvmEdge.Left, this.l.Left),
                (KvmEdge.Right, this.l.Right),
                (KvmEdge.Top, this.l.Above),
                (KvmEdge.Bottom, this.l.Below)
            ];
            var symbol = computer.IsOnline ? "laptopcomputer" : "exclamationmark.triangle.fill";
            section.Cells.Add(ChoiceCell(computer.IsOnline ? computer.Name : this.l.OfflineFormat(computer.Name), symbol, computer.IsOnline ? Ui.Blue : Ui.Orange, sides, place?.Edge, edge =>
            {
                this.kvm.Place(computer.Id, edge is { } e ? KvmArrangement.Centred(this.kvm.OwnScreens, computer.Id, size, e) : null);
                page.RebuildPage();
            }));
            section.Cells.Add(Switch(this.l.SwapFormat(computer.Name), "arrow.left.arrow.right", Ui.Purple, this.kvm.Swapped(computer.Id), on => this.kvm.SetSwapped(computer.Id, on)));
            // Without the clipboard going with the pointer, the Clipboard switch is the way to copy here and paste there.
            var clipboardShared = this.settings.KvmShareClipboard || this.pairing.IsFeatureOn(computer.Id, KvmService.ClipboardFeatureId);
            if (place != null && !clipboardShared && this.pairing.Features.Any(f => f.Id == KvmService.ClipboardFeatureId))
            {
                section.Cells.Add(Button(this.l.ShareClipboardFormat(computer.Name), () =>
                {
                    this.pairing.Set(computer.Id, KvmService.ClipboardFeatureId, true);
                    page.RebuildPage();
                }));
            }
        }
        section.Cells.Add(Button(this.l.OpenComputers, () => page.ShowPage(ComputersLibrary.PageId)));
        return section;
    }

    TableSection CrossingSection()
    {
        var section = Section(this.l.CrossingTitle, this.l.CrossingFooter);
        List<(KvmCross, string)> choices = [(KvmCross.Straight, this.l.Straight), (KvmCross.Push, this.l.Push), (KvmCross.Twice, this.l.Twice)];
        section.Cells.Add(ChoiceCell(this.l.Crossing, "cursorarrow", Ui.Blue, choices, this.settings.KvmCrossWhen, when => this.settings.KvmCrossWhen = when));
        section.Cells.Add(Switch(this.l.KeepHere, "lock.fill", Ui.Orange, this.kvm.Locked, on => this.kvm.Locked = on));
        return section;
    }

    /// <summary>What goes across with the pointer: the clipboard.</summary>
    TableSection CarriedSection(SettingsPageHost page)
    {
        var section = Section(this.l.CarriedTitle, this.kvm.CanDragFiles ? $"{this.l.CarriedFooter} {this.l.CarriedFilesFooter}" : this.l.CarriedFooter);
        section.Cells.Add(Switch(this.l.ClipboardFollows, "doc.on.clipboard", Ui.Teal, this.settings.KvmShareClipboard, on =>
        {
            this.settings.KvmShareClipboard = on;
            page.RebuildPage();
        }));
        if (this.kvm.CanDragFiles)
            section.Cells.Add(Switch(this.l.DraggedFiles, "doc.on.doc", Ui.Teal, this.settings.KvmSendDraggedFiles, on => this.settings.KvmSendDraggedFiles = on));
        return section;
    }

    TableSection KeysSection()
    {
        var mac = OperatingSystem.IsMacOS();
        var section = Section(this.l.KeysTitle, this.l.KeysFooter);
        section.Cells.Add(this.KeyCell(this.l.HomeKey, "house.fill", HomeChoices, this.settings.KvmHomeKey, mac, k => this.settings.KvmHomeKey = k));
        section.Cells.Add(this.KeyCell(this.l.NextKey, "arrow.left.and.right", NextChoices, this.settings.KvmNextKey, mac, k => this.settings.KvmNextKey = k));
        section.Cells.Add(this.KeyCell(this.l.LockKey, "lock.open.fill", LockChoices, this.settings.KvmLockKey, mac, k => this.settings.KvmLockKey = k));
        return section;
    }

    Shiny.Maui.Controls.Cells.CustomCell KeyCell(string title, string symbol, string[] offered, string current, bool mac, Action<string> picked)
    {
        var choices = offered
            .Select(k => (k, KeyShortcuts.Parse(k) is { } s ? KeyShortcuts.Label(s, mac) : k))
            .Append(("", this.l.KeyOff))
            .ToList();
        var value = choices.Any(c => c.Item1 == current) ? current : offered[0];
        return ChoiceCell(title, symbol, Ui.Blue, choices, value, picked);
    }
}
