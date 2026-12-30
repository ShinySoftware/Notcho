using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Duplicates in Settings: the folders looked in (Downloads, Documents, Desktop and Pictures until one is added or
/// removed), each removable, with a button to add another and one to go back to the usual ones; the smallest file
/// compared; and which copy "Select all duplicates" keeps. Nothing here starts a scan: changes show at the tab's next one.
/// </summary>
sealed class DuplicatesPage : ChipSettingsPage
{
    readonly DuplicatesService duplicates;
    readonly DuplicatesSettings settings;
    readonly IFileDialogs dialogs;
    readonly DuplicatesPageLocalized l;

    public DuplicatesPage(DuplicatesService duplicates, DuplicatesSettings settings, IFileDialogs dialogs, DuplicatesPageLocalized l)
    {
        this.duplicates = duplicates;
        this.settings = settings;
        this.dialogs = dialogs;
        this.l = l;
    }

    public override string Id => DuplicatesService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.FoldersSection(page));
        sections.Add(this.CompareSection());
        sections.Add(this.KeepSection());
    }

    TableSection FoldersSection(SettingsPageHost page)
    {
        var section = Section(this.l.Folders, this.l.FoldersFooter);
        var folders = this.duplicates.Folders;
        if (folders.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoFolders, IsSelectable = false, TitleColor = Ui.Secondary });
        foreach (var folder in folders)
            section.Cells.Add(this.FolderCell(folder, page));
        section.Cells.Add(Button(this.l.AddFolder, async () =>
        {
            if (await this.dialogs.PickFolderAsync(this.l.AddFolder) is { Length: > 0 } chosen)
            {
                this.duplicates.AddFolder(chosen);
                page.RebuildPage();
            }
        }));
        if (this.settings.DuplicatesFolders != null)
        {
            section.Cells.Add(Button(this.l.UsualFolders, () =>
            {
                this.duplicates.ResetFolders();
                page.RebuildPage();
            }));
        }
        return section;
    }

    CustomCell FolderCell(string folder, SettingsPageHost page)
    {
        var button = new Button { Text = this.l.Remove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) =>
        {
            this.duplicates.RemoveFolder(folder);
            page.RebuildPage();
        };
        return new CustomCell
        {
            Title = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)),
            Description = folder,
            IconSource = Ui.SymbolSource("folder.fill", 16, Ui.Blue),
            IsSelectable = false,
            CustomContent = button
        };
    }

    TableSection CompareSection()
    {
        var section = Section(this.l.Compare, this.l.CompareFooter);
        IReadOnlyList<(double Value, string Text)> sizes = [.. new[] { 0.1, 1, 10, 100 }.Select(mb => (mb, ByteText.Bytes((long)(mb * 1024 * 1024))))];
        var picked = sizes.Select(s => s.Value).MinBy(v => Math.Abs(v - this.settings.DuplicatesMinimumMegabytes));
        section.Cells.Add(ChoiceCell(this.l.Smallest, "doc.on.doc", Ui.Blue, sizes, picked, mb => this.settings.DuplicatesMinimumMegabytes = mb));
        return section;
    }

    TableSection KeepSection()
    {
        var section = Section(this.l.KeepTitle, this.l.KeepFooter);
        IReadOnlyList<(DuplicateKeep Value, string Text)> choices = [(DuplicateKeep.Oldest, this.l.KeepOldest), (DuplicateKeep.ShortestPath, this.l.KeepShortest)];
        section.Cells.Add(ChoiceCell(this.l.Keep, "checkmark.circle.fill", Ui.Green, choices, this.settings.DuplicatesKeep, keep => this.settings.DuplicatesKeep = keep));
        return section;
    }
}
