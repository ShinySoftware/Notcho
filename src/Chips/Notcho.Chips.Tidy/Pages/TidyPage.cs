using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Tidy in Settings: the folders projects are looked for in (the usual places until one is added or removed), each
/// removable, with a button to add another; how recently built a project has to be to be left alone; and what's cleaned
/// only once it's gone untouched for a week. What's cleaned is ticked on the tab itself.
/// </summary>
sealed class TidyPage : ChipSettingsPage
{
    readonly TidyService tidy;
    readonly IFileDialogs dialogs;
    readonly TidyPageLocalized l;

    public TidyPage(TidyService tidy, IFileDialogs dialogs, TidyPageLocalized l)
    {
        this.tidy = tidy;
        this.dialogs = dialogs;
        this.l = l;
    }

    public override string Id => TidyService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.FoldersSection(page));
        sections.Add(this.IgnoredSection(page));
        sections.Add(this.KeepSection());
        sections.Add(this.CachesSection());
    }

    TableSection FoldersSection(SettingsPageHost page)
    {
        var section = Section(this.l.Folders, this.l.FoldersFooter);
        var folders = this.tidy.Folders;
        if (folders.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoFolders, IsSelectable = false, TitleColor = Ui.Secondary });
        foreach (var folder in folders)
            section.Cells.Add(this.FolderCell(folder, page));
        section.Cells.Add(Button(this.l.AddFolder, async () =>
        {
            if (await this.dialogs.PickFolderAsync(this.l.AddFolder) is { Length: > 0 } chosen)
            {
                this.tidy.AddFolder(chosen);
                page.RebuildPage();
                _ = this.tidy.ScanAsync();
            }
        }));
        return section;
    }

    /// <summary>The folders Tidy never touches: a project kept as it is, a cache someone wants kept.</summary>
    TableSection IgnoredSection(SettingsPageHost page)
    {
        var section = Section(this.l.Ignored, this.l.IgnoredFooter);
        var ignored = this.tidy.Ignored;
        if (ignored.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoIgnored, IsSelectable = false, TitleColor = Ui.Secondary });
        foreach (var folder in ignored)
            section.Cells.Add(this.FolderCell(folder, page, this.tidy.Unignore, "eye.slash", Ui.Secondary));
        section.Cells.Add(Button(this.l.AddIgnored, async () =>
        {
            if (await this.dialogs.PickFolderAsync(this.l.AddIgnored) is { Length: > 0 } chosen)
            {
                this.tidy.Ignore(chosen);
                page.RebuildPage();
                _ = this.tidy.ScanAsync();
            }
        }));
        return section;
    }

    CustomCell FolderCell(string folder, SettingsPageHost page)
        => this.FolderCell(folder, page, this.tidy.RemoveFolder, "folder.fill", Ui.Blue);

    CustomCell FolderCell(string folder, SettingsPageHost page, Action<string> remove, string symbol, Color tint)
    {
        var button = new Button { Text = this.l.Remove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) =>
        {
            remove(folder);
            page.RebuildPage();
            _ = this.tidy.ScanAsync();
        };
        return new CustomCell
        {
            Title = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)),
            Description = folder,
            IconSource = Ui.SymbolSource(symbol, 16, tint),
            IsSelectable = false,
            CustomContent = button
        };
    }

    /// <summary>How recently built a project is left alone: none, a day, a week or a month.</summary>
    TableSection KeepSection()
    {
        var section = Section(this.l.BuildOutput, this.l.BuildOutputFooter);
        var days = (int)Math.Round(this.tidy.KeepRecent.TotalDays);
        List<(int Days, string Text)> choices = [(0, this.l.KeepNone), (1, this.l.KeepDay), (7, this.l.KeepWeek), (30, this.l.KeepMonth)];
        var picked = choices.MinBy(c => Math.Abs(c.Days - days)).Days;
        section.Cells.Add(ChoiceCell(this.l.Keep, "clock", Ui.Blue, choices, picked, d => this.tidy.KeepRecent = TimeSpan.FromDays(d)));
        return section;
    }

    /// <summary>What ages out, and what's never touched: said once, as there's nothing to choose.</summary>
    TableSection CachesSection()
    {
        var section = Section(this.l.Caches, this.l.CachesNote);
        section.Cells.Add(new LabelCell { Title = this.l.CachesList, Description = this.l.AgesNote, IconSource = Ui.SymbolSource("clock", 16, Ui.Orange), IsSelectable = false });
        return section;
    }
}
