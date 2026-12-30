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
/// removable, with a button to add another; how recently built a project has to be to be left alone; what's cleaned
/// only once it's gone untouched for a week; and the automatic cleans, each with what it cleans and how often. What the tab
/// cleans is ticked on the tab itself. Nothing here starts a scan: changes show at the tab's next Scan.
/// </summary>
sealed class TidyPage : ChipSettingsPage
{
    /// <summary>The automatic clean whose form is open, by id: kept across rebuilds, as every change builds the page again.</summary>
    static string? editing;

    readonly TidyService tidy;
    readonly TidyAutoClean auto;
    readonly TidySettings settings;
    readonly IFileDialogs dialogs;
    readonly TidyPageLocalized l;
    readonly TidyTabLocalized names;

    public TidyPage(TidyService tidy, TidyAutoClean auto, TidySettings settings, IFileDialogs dialogs, TidyPageLocalized l, TidyTabLocalized names)
    {
        this.tidy = tidy;
        this.auto = auto;
        this.settings = settings;
        this.dialogs = dialogs;
        this.l = l;
        this.names = names;
    }

    public override string Id => TidyService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.FoldersSection(page));
        sections.Add(this.IgnoredSection(page));
        sections.Add(this.AutomaticSection(page));
        sections.Add(this.KeepSection());
        if (this.tidy.CanTrash)
            sections.Add(this.YourFilesSection());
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

    /// <summary>
    /// The automatic cleans: a row each with what it cleans, how often and when it last ran, Edit, Remove and a switch; the
    /// open one's form (how often, what it cleans, Run now); and a button to add another.
    /// </summary>
    TableSection AutomaticSection(SettingsPageHost page)
    {
        var section = Section(this.l.Automatic, this.auto.CanTellIdle ? this.l.AutomaticFooter : this.l.AutomaticCantTell);
        var jobs = this.settings.TidyJobs;
        if (jobs.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoAutomatic, IsSelectable = false, TitleColor = Ui.Secondary });
        foreach (var job in jobs)
        {
            section.Cells.Add(this.JobRow(job, page));
            if (editing == job.Id)
                this.AddJobForm(section, job, page);
        }
        section.Cells.Add(Button(this.l.AddAutomatic, () =>
        {
            // Starts from what's ticked on the tab, weekly.
            var job = new TidyJob(Guid.NewGuid().ToString("N")[..8], this.tidy.Chosen.ToList(), TidyEvery.Week, true);
            this.settings.TidyJobs = [.. this.settings.TidyJobs, job];
            editing = job.Id;
            page.RebuildPage();
        }));
        return section;
    }

    CustomCell JobRow(TidyJob job, SettingsPageHost page)
    {
        var on = new Switch { IsToggled = job.On, VerticalOptions = LayoutOptions.Center };
        on.Toggled += (_, e) => this.Update(job.Id, j => j with { On = e.Value });
        var buttons = new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                SmallButton(editing == job.Id ? this.l.Done : this.l.Edit, () =>
                {
                    editing = editing == job.Id ? null : job.Id;
                    page.RebuildPage();
                }),
                SmallButton(this.l.Remove, () =>
                {
                    this.settings.TidyJobs = this.settings.TidyJobs.Where(j => j.Id != job.Id).ToList();
                    editing = null;
                    page.RebuildPage();
                }),
                on
            }
        };
        return new CustomCell
        {
            Title = this.Summary(job),
            Description = this.About(job),
            IconSource = Ui.SymbolSource("clock.arrow.circlepath", 16, job.On ? Ui.Blue : Ui.Secondary),
            IsSelectable = false,
            CustomContent = buttons
        };
    }

    /// <summary>The open job's form: how often, what it cleans (a chip per row there can be), and Run now.</summary>
    void AddJobForm(TableSection section, TidyJob job, SettingsPageHost page)
    {
        List<(TidyEvery Every, string Text)> choices = [(TidyEvery.Day, this.l.EveryDay), (TidyEvery.Week, this.l.EveryWeek), (TidyEvery.Month, this.l.EveryMonth)];
        section.Cells.Add(ChoiceCell(this.l.HowOften, "calendar", Ui.Blue, choices, job.Every, every => this.Update(job.Id, j => j with { Every = every })));

        var chosen = job.Rows.ToHashSet();
        var chips = TidyService.AllRowIds().Select(id => Chip(TidyTab.RowName(id, this.names), () =>
        {
            this.Update(job.Id, j => j with { Rows = chosen.Contains(id) ? j.Rows.Where(r => r != id).ToList() : [.. j.Rows, id] });
            page.RebuildPage();
        }, selected: chosen.Contains(id), tint: Ui.Blue));
        section.Cells.Add(Captioned(this.l.WhatItCleans, ChipRows(chips), this.l.WhatItCleansNote));

        section.Cells.Add(Button(this.l.RunNow, () =>
        {
            page.Toast(this.l.Running);
            _ = this.RunNowAsync(job.Id, page);
        }));
    }

    async Task RunNowAsync(string jobId, SettingsPageHost page)
    {
        await this.auto.RunNowAsync(jobId);
        if (this.settings.TidyJobs.FirstOrDefault(j => j.Id == jobId) is { LastRun: not null } ran)
            page.Toast(this.l.RanFormat(ByteText.Bytes(ran.LastFreed)), SettingsToastKind.Success);
        page.RebuildPage();
    }

    /// <summary>Changes one job, read fresh: a run may have written its last run meanwhile.</summary>
    void Update(string id, Func<TidyJob, TidyJob> change)
        => this.settings.TidyJobs = this.settings.TidyJobs.Select(j => j.Id == id ? change(j) : j).ToList();

    /// <summary>The job's rows by name, the first three and how many more.</summary>
    string Summary(TidyJob job)
    {
        if (job.Rows.Count == 0)
            return this.l.NothingChosen;
        var shown = job.Rows.Take(3).Select(id => TidyTab.RowName(id, this.names));
        var text = String.Join(", ", shown);
        return job.Rows.Count > 3 ? this.l.AndMoreFormat(text, job.Rows.Count - 3) : text;
    }

    /// <summary>How often, and when it last ran and what it freed.</summary>
    string About(TidyJob job)
    {
        var every = job.Every switch
        {
            TidyEvery.Day => this.l.EveryDay,
            TidyEvery.Week => this.l.EveryWeek,
            _ => this.l.EveryMonth
        };
        var last = job.LastRun is { } at
            ? this.l.LastRanFormat(TabParts.Age(DateTimeOffset.UtcNow - at), ByteText.Bytes(job.LastFreed))
            : this.l.NotRunYet;
        return $"{every} · {last}";
    }

    static View SmallButton(string title, Action tapped)
    {
        var button = new Button { Text = title, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) => tapped();
        return button;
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

    /// <summary>
    /// What counts as a large file not opened lately: from 50, 100 or 500 MB, unopened for 3, 6 or 12 months. Only where the
    /// head has a Trash, as that's the only place the person's files go.
    /// </summary>
    TableSection YourFilesSection()
    {
        var section = Section(this.l.YourFiles, this.l.YourFilesFooter);
        var sizes = YourFiles.SizeChoices.Select(mb => (mb, ByteText.Bytes(mb * 1000L * 1000))).ToList();
        section.Cells.Add(ChoiceCell(this.l.LargerThan, "doc", Ui.Blue, sizes, this.settings.TidyLargeMinMb, mb => this.settings.TidyLargeMinMb = mb));
        var months = YourFiles.MonthChoices.Select(m => (m, this.l.MonthsFormat(m))).ToList();
        section.Cells.Add(ChoiceCell(this.l.NotOpenedFor, "clock", Ui.Blue, months, this.settings.TidyLargeUnusedMonths, m => this.settings.TidyLargeUnusedMonths = m));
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
