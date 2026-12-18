using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Hosts, the hosts file's editor: every entry, each turned on or off, edited in place (its address, names and
/// comment, each field's problem shown under it) or removed, the system's own locked; a form to add another; then
/// saving, which asks for an administrator's password, with Revert, and putting the backup of the last save back.
/// Settings holds the editing rather than the tab, as typing an address and names, and seeing what's wrong with each,
/// needs more room than the notch has; the tab turns entries on and off and saves.
/// </summary>
sealed class HostsPage : ChipSettingsPage
{
    readonly HostsService hosts;
    readonly HostsSettings settings;
    readonly HostsText text;
    readonly HostsPageLocalized l;
    SettingsPageHost page = null!;

    // The form, kept across rebuilds (as the World Clock page keeps its search): which line is being edited (null for a
    // new entry), what's typed, whether its problems are shown yet, and whether a restore waits on its confirmation.
    static int? editing;
    static string address = "";
    static string names = "";
    static string comment = "";
    static bool checkedForm;
    static bool confirmingRestore;

    public HostsPage(HostsService hosts, HostsSettings settings, HostsText text, HostsPageLocalized l)
    {
        this.hosts = hosts;
        this.settings = settings;
        this.text = text;
        this.l = l;
    }

    public override string Id => HostsService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;

    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        this.hosts.Changed += this.OnChanged;
        this.hosts.Refresh();
    }

    public override void Disappearing() => this.hosts.Changed -= this.OnChanged;

    void OnChanged(object? sender, EventArgs e) => this.page.RebuildPage();

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        if (!this.hosts.IsLoaded)
            this.hosts.Reload();
        // The line being edited may have gone (reloaded, reverted, removed).
        if (editing is { } id && this.hosts.Document.Line(id)?.Entry == null)
            ClearForm();

        sections.Add(this.EntriesSection());
        if (this.hosts.CanWrite)
            sections.Add(this.SaveSection());
        sections.Add(this.FileSection());
    }

    /// <summary>Every entry, the one being edited opened up under it, and the form for a new one last.</summary>
    TableSection EntriesSection()
    {
        var lines = this.hosts.Document.Lines;
        var others = lines.Count(l => l.Entry == null && l.Text.Trim().Length > 0);
        var section = Section(this.l.Entries, others > 0 ? this.l.EntriesKeptFormat(others) : this.l.EntriesFooter);
        var entries = this.hosts.Document.Entries.ToList();
        if (entries.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoEntries, IsSelectable = false, TitleColor = Ui.Secondary });
        foreach (var line in entries)
        {
            section.Cells.Add(this.EntryRow(line));
            if (editing == line.Id)
                this.AddForm(section, line);
        }
        if (this.hosts.CanWrite && editing == null)
            this.AddForm(section, null);
        return section;
    }

    /// <summary>An entry's row: its names, its address and comment or its problems, and its buttons.</summary>
    CustomCell EntryRow(HostsLine line)
    {
        var entry = line.Entry!;
        var problems = this.hosts.ProblemsOn(line.Id);
        var error = problems.Any(p => !p.IsWarning);
        var about = entry.Comment is { } note ? $"{entry.Address} · {note}" : entry.Address;
        if (problems.Count > 0)
            about += "\n" + String.Join("\n", problems.Select(this.text.Problem));

        var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (entry.IsSystem)
        {
            buttons.Children.Add(Ui.Label(this.l.System, 12, color: Ui.Secondary).CenteredVertically());
        }
        else if (this.hosts.CanWrite && !this.hosts.Saving)
        {
            if (!error)
            {
                buttons.Children.Add(Ui.SymbolButton(
                    entry.Enabled ? "checkmark.circle.fill" : "circle",
                    () => this.hosts.Toggle(line.Id),
                    14,
                    entry.Enabled ? Ui.Blue : Ui.Secondary,
                    entry.Enabled ? this.l.TurnOff : this.l.TurnOn,
                    Ui.Separator));
            }
            buttons.Children.Add(this.SmallButton(this.l.Edit, () => this.Change(() => OpenForm(line.Id, entry))));
            buttons.Children.Add(this.SmallButton(this.l.Remove, () =>
            {
                if (editing == line.Id)
                    ClearForm();
                this.hosts.Remove(line.Id);
            }));
        }

        var symbol = entry.IsSystem ? "lock.fill" : problems.Count > 0 ? "exclamationmark.triangle.fill" : "network";
        var tint = error ? Ui.Red : problems.Count > 0 ? Ui.Orange : entry.IsSystem ? Ui.Secondary : entry.Enabled ? Ui.Teal : Ui.Tertiary;
        return new CustomCell
        {
            Title = (line.Edited ? "• " : "") + (entry.NamesText.Length > 0 ? entry.NamesText : "—") + (entry.Enabled ? "" : $" ({this.l.Off})"),
            Description = about,
            IconSource = Ui.SymbolSource(symbol, 16, tint),
            IsSelectable = false,
            CustomContent = buttons
        };
    }

    /// <summary>
    /// The form: the address, the names and the comment, each with its problems under it once Add or Done was pressed,
    /// then Add (or Done and Cancel for an entry being edited).
    /// </summary>
    void AddForm(TableSection section, HostsLine? line)
    {
        var candidate = Candidate(line?.Entry);
        var problems = checkedForm ? HostsValidation.Check(candidate, line?.Id ?? -1) : [];

        section.Cells.Add(this.Field(line == null ? this.l.NewAddress : this.l.Address, address, "192.168.1.20", "network", v => address = v));
        this.AddProblems(section, problems.Where(p => p.Kind == HostsProblemKind.Address));
        section.Cells.Add(this.Field(this.l.Names, names, "app.test www.app.test", "globe", v => names = v));
        this.AddProblems(section, problems.Where(p => p.Kind is not HostsProblemKind.Address and not HostsProblemKind.Comment));
        if (checkedForm && candidate.IsSystem)
            section.Cells.Add(new LabelCell { Title = this.l.SystemName, TitleColor = Ui.Red, IsSelectable = false, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 14, Ui.Red) });
        section.Cells.Add(this.Field(this.l.Comment, comment, this.l.CommentPlaceholder, "text.bubble", v => comment = v));
        this.AddProblems(section, problems.Where(p => p.Kind == HostsProblemKind.Comment));

        section.Cells.Add(Button(line == null ? this.l.Add : this.l.Done, () => this.Commit(line)));
        if (line != null)
            section.Cells.Add(Button(this.l.Cancel, () => this.Change(ClearForm)));
    }

    /// <summary>
    /// A text box that keeps what's typed in the form's fields as it's typed, so a rebuild doesn't lose it. It has an icon
    /// so its title starts where the entries' titles above it do, and is wide enough for its whole example.
    /// </summary>
    EntryCell Field(string title, string value, string placeholder, string symbol, Action<string> typed)
    {
        var cell = new EntryCell { Title = title, ValueText = value, Placeholder = placeholder, IconSource = Ui.SymbolSource(symbol, 16, Ui.Teal) };
        SettingsForm.FitPlaceholder(cell, placeholder);
        cell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == EntryCell.ValueTextProperty.PropertyName)
                typed(cell.ValueText ?? "");
        };
        return cell;
    }

    void AddProblems(TableSection section, IEnumerable<HostsProblem> problems)
    {
        foreach (var problem in problems)
            section.Cells.Add(new LabelCell { Title = this.text.Problem(problem), TitleColor = Ui.Red, IsSelectable = false, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 14, Ui.Red) });
    }

    /// <summary>Adds the entry, or puts the edited one back, when nothing in it is wrong; shows what is otherwise.</summary>
    void Commit(HostsLine? line)
    {
        var candidate = Candidate(line?.Entry);
        if (HostsValidation.Check(candidate, line?.Id ?? -1).Count > 0 || candidate.IsSystem)
        {
            checkedForm = true;
            this.page.RebuildPage();
            return;
        }
        ClearForm();
        if (line == null)
            this.hosts.Add(candidate);
        else
            this.hosts.Replace(line.Id, candidate);
    }

    /// <summary>Saving: where the file stands, Save and Revert, and flushing the DNS cache after.</summary>
    TableSection SaveSection()
    {
        var section = Section(this.l.Saving, this.l.SavingFooter);
        var status = this.text.Status(this.hosts);
        section.Cells.Add(new LabelCell
        {
            Title = status?.Text ?? this.l.UpToDate,
            TitleColor = status?.Color ?? Ui.Secondary,
            IconSource = Ui.SymbolSource("doc.text", 16, Ui.Blue),
            IsSelectable = false
        });
        if (this.hosts.ChangedOnDisk)
            section.Cells.Add(Button(this.l.Reload, this.hosts.Reload));
        if (this.hosts.CanSave)
            section.Cells.Add(Button(this.l.Save, () => _ = this.hosts.SaveAsync()));
        if (this.hosts.IsDirty && !this.hosts.Saving && !this.hosts.ChangedOnDisk)
            section.Cells.Add(Button(this.l.Revert, () => this.Change(() =>
            {
                ClearForm();
                this.hosts.Revert();
            })));
        var flush = Switch(this.l.FlushDns, "arrow.triangle.2.circlepath", Ui.Teal, this.settings.HostsFlushDns, on => this.settings.HostsFlushDns = on);
        flush.Description = this.l.FlushDnsNote;
        section.Cells.Add(flush);
        return section;
    }

    /// <summary>The file, its backup, and putting the backup back (asked once more before it's done).</summary>
    TableSection FileSection()
    {
        var section = Section(this.l.File, this.hosts.CanWrite ? this.l.FileFooter : this.l.ReadOnlyFooter);
        section.Cells.Add(new LabelCell { Title = this.l.HostsFile, Description = this.hosts.HostsPath, IsSelectable = false, IconSource = Ui.SymbolSource("doc.text", 16, Ui.Secondary) });
        if (this.hosts.BackupAt is not { } at)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NoBackup, IsSelectable = false, TitleColor = Ui.Secondary });
            return section;
        }
        section.Cells.Add(new LabelCell
        {
            Title = this.l.BackupFormat(at.ToString("g")),
            Description = this.hosts.BackupPath,
            IsSelectable = false,
            IconSource = Ui.SymbolSource("clock.arrow.circlepath", 16, Ui.Secondary)
        });
        if (!this.hosts.CanWrite || this.hosts.Saving)
            return section;
        if (!confirmingRestore)
        {
            section.Cells.Add(Button(this.l.Restore, () => this.Change(() => confirmingRestore = true)));
            return section;
        }
        section.Cells.Add(new LabelCell { Title = this.l.RestoreConfirm, TitleColor = Ui.Orange, IsSelectable = false });
        section.Cells.Add(new ButtonCell
        {
            Title = this.l.RestoreNow,
            ButtonTextColor = Ui.Red,
            Command = new Command(() =>
            {
                confirmingRestore = false;
                ClearForm();
                _ = this.hosts.RestoreBackupAsync();
            })
        });
        section.Cells.Add(Button(this.l.Cancel, () => this.Change(() => confirmingRestore = false)));
        return section;
    }

    View SmallButton(string title, Action tapped)
    {
        var button = new Button { Text = title, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) => tapped();
        return button;
    }

    /// <summary>The entry the form holds: an edited one keeps whether it's on, a new one starts on.</summary>
    static HostsEntry Candidate(HostsEntry? was)
    {
        var note = comment.Trim();
        return new HostsEntry(address.Trim(), HostsValidation.SplitNames(names), note.Length > 0 ? note : null, was?.Enabled ?? true);
    }

    static void OpenForm(int id, HostsEntry entry)
    {
        editing = id;
        address = entry.Address;
        names = entry.NamesText;
        comment = entry.Comment ?? "";
        checkedForm = false;
    }

    static void ClearForm()
    {
        editing = null;
        address = names = comment = "";
        checkedForm = false;
    }

    void Change(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
