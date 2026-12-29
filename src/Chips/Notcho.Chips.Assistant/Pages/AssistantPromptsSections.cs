using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// The person's own part of Settings ▸ Assistant: instructions of their own, given to every conversation after the
/// Assistant's, and the prompts saved to type after a slash, each with its own form (its name and its text), and Add.
/// What's typed is saved by its Save (or Return in a name), never as it's typed.
/// </summary>
sealed class AssistantPromptsSections
{
    const string InstructionsField = "instructions";

    /// <summary>The instructions' form, kept across rebuilds so what's typed stays unsaved until Save.</summary>
    static readonly SettingsForm instructionsForm = new();
    /// <summary>Each prompt's form, by its id: kept across rebuilds, so another prompt's save keeps what's typed in this one.</summary>
    static readonly Dictionary<string, SettingsForm> forms = [];

    readonly AssistantSettings settings;
    readonly AssistantPromptsSectionsLocalized l;
    SettingsPageHost page = null!;

    public AssistantPromptsSections(AssistantSettings settings, AssistantPromptsSectionsLocalized l)
    {
        this.settings = settings;
        this.l = l;
    }

    /// <summary>The instructions, then the prompts: what they are and Add, then a section for each.</summary>
    public void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.InstructionsSection());
        sections.Add(this.PromptsSection());
        foreach (var prompt in this.settings.AssistantPrompts)
            sections.Add(this.PromptSection(prompt));
    }

    TableSection InstructionsSection()
    {
        var section = Section(this.l.Instructions, this.l.InstructionsFooter);
        instructionsForm.Begin();
        var saved = this.settings.AssistantInstructions;
        instructionsForm.Field(InstructionsField, saved, text => this.settings.AssistantInstructions = text, trim: false);
        section.Cells.Add(this.TextCell(null, instructionsForm, InstructionsField, saved, this.l.InstructionsPlaceholder, 110));
        instructionsForm.AddSaveRow(section, this.page.RebuildPage);
        return section;
    }

    TableSection PromptsSection()
    {
        var section = Section(this.l.Prompts, this.l.PromptsFooterFormat(String.Join(", ", AssistantPromptRules.Placeholders)));
        section.Cells.Add(Button(this.l.AddPrompt, () => this.Changed(this.Add)));
        return section;
    }

    TableSection PromptSection(AssistantPrompt prompt)
    {
        var id = prompt.Id;
        var section = Section("/" + prompt.Name, null);
        if (!forms.TryGetValue(id, out var form))
        {
            form = new SettingsForm();
            forms[id] = form;
        }
        form.Begin();
        section.Cells.Add(form.Entry("name", this.l.Name, prompt.Name, this.l.NamePlaceholder, name => this.Rename(id, name)));
        form.Field("text", prompt.Text, text => this.Update(id, p => p with { Text = text }), trim: false);
        section.Cells.Add(this.TextCell(this.l.Text, form, "text", prompt.Text, this.l.TextPlaceholder, 90));
        form.AddSaveRow(section, this.page.RebuildPage);
        var delete = Chip(this.l.Delete, () => this.Changed(() =>
        {
            forms.Remove(id);
            this.settings.AssistantPrompts = this.settings.AssistantPrompts.Where(p => p.Id != id).ToList();
        }), false, Ui.Red, "trash");
        section.Cells.Add(new CustomCell { IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(0, 6), WidthRequest = CellContentWidth, Content = ChipRows([delete]) } });
        return section;
    }

    /// <summary>A box of as many lines as the text likes, its spaces and lines kept as typed, saved with its form.</summary>
    CustomCell TextCell(string? title, SettingsForm form, string field, string saved, string placeholder, double height)
    {
        var editor = new Editor
        {
            Text = form.Value(field, saved),
            Placeholder = placeholder,
            HeightRequest = height,
            FontSize = 13,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        editor.TextChanged += (_, _) => form.Typed(field, editor.Text ?? "");
        var content = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(12, 8) };
        if (title != null)
            content.Children.Add(Ui.Label(title, 14));
        content.Children.Add(editor);
        return new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = content };
    }

    /// <summary>A new prompt, named so it's unique, its text to be typed.</summary>
    void Add()
    {
        var all = this.settings.AssistantPrompts;
        var name = AssistantPromptRules.UniqueName(this.l.NewName, all.Select(p => p.Name));
        this.settings.AssistantPrompts = [.. all, new AssistantPrompt(Guid.NewGuid().ToString("N")[..12], name, "")];
    }

    /// <summary>A name saved: cleaned, and kept unique among the other prompts' (a number after it when another has it).</summary>
    void Rename(string id, string typed)
    {
        var others = this.settings.AssistantPrompts.Where(p => p.Id != id).Select(p => p.Name);
        var name = AssistantPromptRules.UniqueName(typed, others, this.l.NewName);
        this.Update(id, p => p with { Name = name });
    }

    void Update(string id, Func<AssistantPrompt, AssistantPrompt> change)
        => this.settings.AssistantPrompts = this.settings.AssistantPrompts.Select(p => p.Id == id ? change(p) : p).ToList();

    void Changed(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
