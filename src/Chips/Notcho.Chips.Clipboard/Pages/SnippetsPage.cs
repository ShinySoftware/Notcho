using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Snippets in Settings: Add, then a section for each (its name, abbreviation and text, moved up or down, deleted), and
/// text expansion (on or off, when an abbreviation goes, and Accessibility when it's needed). Typing saves a moment after
/// it pauses without building the page again, so the field being typed in keeps the keyboard.
/// </summary>
sealed class SnippetsPage : ChipSettingsPage
{
    readonly SnippetService snippets;
    readonly SnippetsPageLocalized l;
    /// <summary>Saves for edits still waiting on their pause: run before the page is built again or Settings closes.</summary>
    readonly List<Action> pending = [];
    SettingsPageHost page = null!;

    public SnippetsPage(SnippetService snippets, SnippetsPageLocalized l)
    {
        this.snippets = snippets;
        this.l = l;
    }

    public override string Id => SnippetService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Computers;
    public override string? Symbol => "doc.text";
    public override int Order => 174;

    // Accessibility may have been allowed since: the system says nothing when it is.
    public override void Appearing(SettingsPageHost page) => this.snippets.FollowTyping();

    public override void Flush()
    {
        foreach (var save in this.pending)
            save();
    }

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        this.pending.Clear();
        if (this.snippets.CanExpand)
            sections.Add(this.ExpansionSection());
        sections.Add(this.SnippetsSection());
        var all = this.snippets.Snippets;
        for (var i = 0; i < all.Count; i++)
            sections.Add(this.SnippetSection(all[i], i, all.Count));
    }

    /// <summary>Text expansion: on or off, Accessibility while it's needed, and when an abbreviation goes.</summary>
    TableSection ExpansionSection()
    {
        var section = Section(this.l.ExpansionTitle, this.l.ExpansionFooter);
        section.Cells.Add(Switch(this.l.ExpandAsYouType, "keyboard", Ui.Purple, this.snippets.ExpansionOn, on => this.Changed(() => this.snippets.SetExpansion(on))));
        if (!this.snippets.ExpansionOn)
            return section;
        if (!this.snippets.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.snippets.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                {
                    this.snippets.FollowTyping();
                    this.page.RebuildPage();
                });
            }));
        }
        section.Cells.Add(ChoiceCell(this.l.Trigger, "text.alignleft", Ui.Blue,
            [(ExpansionTrigger.Delimiter, this.l.TriggerDelimiter), (ExpansionTrigger.Immediately, this.l.TriggerImmediately)], this.snippets.Trigger,
            t => this.snippets.SetTrigger(t)));
        return section;
    }

    /// <summary>What snippets are, the placeholders, and Add.</summary>
    TableSection SnippetsSection()
    {
        var section = Section(this.l.SnippetsTitle, this.l.PlaceholdersFormat("{date}", "{time}", "{clipboard}", "{cursor}"));
        section.Cells.Add(Button(this.l.AddSnippet, () => this.Changed(() => this.snippets.Add(this.l.NewSnippet))));
        return section;
    }

    TableSection SnippetSection(Snippet snippet, int index, int count)
    {
        var id = snippet.Id;
        var section = Section(snippet.Title.Length > 0 ? snippet.Title : this.l.NewSnippet, null);
        section.Cells.Add(DebouncedEntry(this.l.Name, snippet.Name, this.l.NamePlaceholder, name => this.snippets.Update(id, s => s with { Name = name })));
        section.Cells.Add(DebouncedEntry(this.l.Abbreviation, snippet.Abbreviation, this.l.AbbreviationPlaceholder, abbreviation => this.snippets.Update(id, s => s with { Abbreviation = abbreviation })));
        var clash = this.snippets.SameAbbreviation(snippet).FirstOrDefault();
        if (clash != null)
            section.Cells.Add(new LabelCell { Title = this.l.SameAbbreviationFormat(clash.Title), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
        section.Cells.Add(this.TextCell(snippet));

        var actions = new List<View>();
        if (index > 0)
            actions.Add(Chip(this.l.MoveUp, () => this.Changed(() => this.snippets.Move(id, -1)), false, Ui.Blue, "chevron.up"));
        if (index < count - 1)
            actions.Add(Chip(this.l.MoveDown, () => this.Changed(() => this.snippets.Move(id, 1)), false, Ui.Blue, "chevron.down"));
        actions.Add(Chip(this.l.Delete, () => this.Changed(() => this.snippets.Remove(id)), false, Ui.Red, "trash"));
        section.Cells.Add(new CustomCell { IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(0, 6), WidthRequest = CellContentWidth, Content = ChipRows(actions) } });
        return section;
    }

    /// <summary>The snippet's text, as many lines as it likes: saved once typing pauses, and when the editor's left.</summary>
    CustomCell TextCell(Snippet snippet)
    {
        var id = snippet.Id;
        var editor = new Editor
        {
            Text = snippet.Text,
            Placeholder = this.l.TextPlaceholder,
            HeightRequest = 110,
            FontSize = 13,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        var edits = 0;
        var saved = snippet.Text;
        void Save()
        {
            if (editor.Text is { } text && text != saved)
            {
                saved = text;
                this.snippets.Update(id, s => s with { Text = text });
            }
        }
        this.pending.Add(Save);
        editor.TextChanged += (_, _) =>
        {
            var edit = ++edits;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), () =>
            {
                if (edit == edits)
                    Save();
            });
        };
        editor.Unfocused += (_, _) =>
        {
            edits++;
            Save();
        };
        var content = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(12, 8), Children = { Ui.Label(this.l.Text, 14), editor } };
        return new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = content };
    }

    /// <summary>A change that adds, removes or moves sections: what's being typed is saved first, and the page built again after.</summary>
    void Changed(Action change)
    {
        this.Flush();
        change();
        this.page.RebuildPage();
    }
}
