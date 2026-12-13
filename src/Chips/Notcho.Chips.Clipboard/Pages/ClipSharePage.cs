using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Clipboard sharing: on or off, and the computers it reaches. Pairing them, and switching the clipboard on or off for
/// each, is Notcho pairing's, in Settings ▸ Computers, which this page opens.
/// </summary>
sealed class ClipSharePage : ChipSettingsPage
{
    readonly ClipShareSettings settings;
    readonly ClipShareService share;
    readonly ClipSharePageLocalized l;
    SettingsPageHost? page;

    public ClipSharePage(ClipShareSettings settings, ClipShareService share, ClipSharePageLocalized l)
    {
        this.settings = settings;
        this.share = share;
        this.l = l;
    }

    public override string Id => "ClipShare";
    public override string Title => this.l.CategoryClipShare;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Computers;
    public override int Order => 175;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        var section = Section(this.l.CategoryClipShare, this.l.ClipShareFooter);
        section.Cells.Add(Switch(this.l.ClipShareOn, "doc.on.clipboard", Ui.Blue, this.settings.ClipShareEnabled, on => this.settings.ClipShareEnabled = on).Tour("clipshare.switch"));
        var computers = this.share.SharingWith;
        if (computers.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.ClipShareNonePaired, TitleColor = Ui.Secondary, IsSelectable = false });
        foreach (var computer in computers)
        {
            section.Cells.Add(new LabelCell
            {
                Title = computer.Name,
                Description = computer.IsOnline ? this.l.ClipShareOnline : this.l.ClipShareOffline,
                IconSource = Ui.SymbolSource("laptopcomputer", 16, computer.IsOnline ? Ui.Green : Ui.Tertiary),
                IsSelectable = false
            });
        }
        section.Cells.Add(Button(this.l.ClipShareComputers, () => page.ShowPage(ComputersLibrary.PageId)));
        sections.Add(section);
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        this.share.Changed += this.OnChanged;
    }

    public override void Disappearing() => this.share.Changed -= this.OnChanged;

    void OnChanged(object? sender, EventArgs e) => this.page?.RebuildPage();
}
