using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Chips;

/// <summary>
/// Text boxes in Settings that are saved only when Save (or Return in one of them) is pressed: never as they're typed in,
/// nor when the cursor leaves them, so a half-typed name, key, address or port is never put to use. Under them a row comes
/// up once anything differs from what's saved, saying so, with Revert and Save.
/// <para>
/// A page keeps its form in a static field, as it keeps anything else that must outlive the page being built again: what's
/// typed lives in the form, not the boxes, so a rebuild (or a visit to another page and back) shows it still unsaved. Each
/// build starts with <see cref="Begin"/>, adds its boxes with <see cref="Entry"/> (or <see cref="Field"/> for a box of its
/// own), and puts a <see cref="SaveRow"/> after them. A long section with boxes here and there (a deck key's) puts a row
/// after each group: each row is for the boxes since the one before, and only the rows whose boxes changed come up.
/// Switches, chips and buttons still act at once, as they do everywhere on a Mac; a form is for what's typed.
/// </para>
/// </summary>
public sealed class SettingsForm
{
    static readonly ChipSettingsPageLocalized L = new(Strings.For<ChipSettingsPage>());

    // What's typed and not saved, by field: kept for fields not shown in this build too, so a form closed and opened
    // again (or a page left and come back to) still has it.
    readonly Dictionary<string, string> drafts = [];
    // The fields in this build: what each has saved, how to save it, and whether what's typed is trimmed (not a text's
    // own lines and spaces).
    readonly Dictionary<string, (string Saved, Action<string> Apply, bool Trim)> fields = [];
    // The save rows in this build, each with the fields above it since the row before; and the fields not yet under one.
    readonly List<(List<string> Fields, Action<bool> Show)> rows = [];
    readonly List<string> unrowed = [];
    Action? saved;

    /// <summary>Starts a build: the fields are the ones added after this.</summary>
    public void Begin()
    {
        this.fields.Clear();
        this.rows.Clear();
        this.unrowed.Clear();
        this.saved = null;
    }

    /// <summary>Whether anything shown differs from what's saved.</summary>
    public bool IsDirty => this.fields.Keys.Any(this.drafts.ContainsKey);

    /// <summary>What a field shows: what's typed in it, or what's saved.</summary>
    public string Value(string field, string saved) => this.drafts.TryGetValue(field, out var draft) ? draft : saved;

    /// <summary>Puts text in a field as if it were typed (a model picked from a list), to be saved with the rest.</summary>
    public void Set(string field, string text) => this.Typed(field, text);

    /// <summary>
    /// A text box for a field, showing what's typed or else <paramref name="saved"/>. <paramref name="apply"/> gets the
    /// text (trimmed) only when the form is saved, and only if it differs. Return saves the boxes its row is for.
    /// <paramref name="icon"/> puts its title where the titles of rows with an icon are, and where
    /// <see cref="SettingsKit.Captioned"/> rows start, so a box among those lines up with them.
    /// </summary>
    public EntryCell Entry(string field, string title, string saved, string placeholder, Action<string> apply, bool password = false, ImageSource? icon = null)
    {
        this.Field(field, saved, apply);
        var cell = new EntryCell { Title = title, ValueText = this.Value(field, saved), Placeholder = placeholder, IsPassword = password, IconSource = icon };
        cell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == EntryCell.ValueTextProperty.PropertyName)
                this.Typed(field, cell.ValueText ?? "");
        };
        cell.Completed += (_, _) => this.Returned(field);
        FitPlaceholder(cell, placeholder);
        return cell;
    }

    /// <summary>
    /// Widens an empty box to show its whole placeholder. The cell's box is as wide as its text, at least 120 points, and
    /// the placeholder isn't measured, so an example address ("https://example.com or host:443") was cut off a third of
    /// the way in. Capped at half the cell, so the title beside it keeps its room. Public for a box a page makes outside a
    /// form (Hosts' entry form, kept as it's typed).
    /// </summary>
    public static void FitPlaceholder(EntryCell cell, string placeholder)
    {
        var box = Boxes(cell).FirstOrDefault();
        if (box == null || placeholder.Length == 0)
            return;
        var wanted = Math.Ceiling(Ui.Platform.TextWidth(placeholder, 16, false)) + 8;
        box.MinimumWidthRequest = Math.Min(Math.Max(box.MinimumWidthRequest, wanted), SettingsKit.CellContentWidth / 2);
    }

    /// <summary>The text boxes inside a view, however deep its layout puts them.</summary>
    static IEnumerable<Entry> Boxes(IVisualTreeElement view)
        => view.GetVisualChildren().SelectMany(child => child is Entry box ? [box] : Boxes(child));

    /// <summary>
    /// A field typed into elsewhere (an editor of its own, a box in a custom cell): call <see cref="Typed"/> as it changes,
    /// and <see cref="Returned"/> on Return where that's wanted. <paramref name="trim"/> false keeps a text's own leading
    /// and trailing spaces and lines (a snippet, a script).
    /// </summary>
    public void Field(string field, string saved, Action<string> apply, bool trim = true)
    {
        this.fields[field] = (saved, apply, trim);
        this.unrowed.Add(field);
    }

    /// <summary>Text typed into a field: kept unsaved, or dropped as a draft once it's back to what's saved.</summary>
    public void Typed(string field, string text)
    {
        if (this.fields.TryGetValue(field, out var known) && known.Saved == (known.Trim ? text.Trim() : text))
            this.drafts.Remove(field);
        else
            this.drafts[field] = text;
        this.ShowRows();
    }

    /// <summary>Return pressed in a field: saves the boxes of its row (as that row's Save would).</summary>
    public void Returned(string field)
    {
        var row = this.rows.FirstOrDefault(r => r.Fields.Contains(field));
        this.SaveFields(row.Fields ?? [.. this.fields.Keys]);
    }

    /// <summary>
    /// The row that comes up while any box above it (since the row before) is unsaved: Unsaved changes, Revert and Save.
    /// <paramref name="saved"/> runs after a save or a revert (most pages build themselves again).
    /// </summary>
    public CustomCell SaveRow(Action saved)
    {
        this.saved = saved;
        List<string> mine = [.. this.unrowed];
        this.unrowed.Clear();

        var revert = new Button { Text = L.Revert, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center, AutomationId = "Form revert" };
        revert.Clicked += (_, _) => this.RevertFields(mine);
        var save = new Button
        {
            Text = L.Save,
            FontSize = 12,
            Padding = new Thickness(14, 2),
            VerticalOptions = LayoutOptions.Center,
            BackgroundColor = Ui.Blue,
            TextColor = Colors.White,
            AutomationId = "Form save"
        };
        save.Clicked += (_, _) => this.SaveFields(mine);
        var cell = new CustomCell
        {
            Title = L.UnsavedChanges,
            TitleColor = Ui.Orange,
            IconSource = Ui.SymbolSource("pencil.circle.fill", 16, Ui.Orange),
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { revert, save } }
        };
        this.rows.Add((mine, SettingsKit.Optional(cell, mine.Any(this.drafts.ContainsKey))));
        return cell;
    }

    /// <summary>Adds the save row to a section, after the boxes it's for.</summary>
    public void AddSaveRow(TableSection section, Action saved) => section.Cells.Add(this.SaveRow(saved));

    /// <summary>Saves every field shown that differs from what's saved (a Done that closes the form), then forgets what was typed.</summary>
    public void Save() => this.SaveFields([.. this.fields.Keys]);

    /// <summary>Forgets everything typed, shown or not (the thing the form edits went away).</summary>
    public void Discard()
    {
        this.drafts.Clear();
        this.ShowRows();
    }

    void SaveFields(IEnumerable<string> which)
    {
        var changed = which.Where(f => this.drafts.ContainsKey(f) && this.fields.ContainsKey(f)).ToList();
        foreach (var field in changed)
        {
            var (savedText, apply, trim) = this.fields[field];
            var text = trim ? this.drafts[field].Trim() : this.drafts[field];
            this.drafts.Remove(field);
            if (text != savedText)
                apply(text);
        }
        this.Done();
    }

    void RevertFields(IEnumerable<string> which)
    {
        foreach (var field in which)
            this.drafts.Remove(field);
        this.Done();
    }

    void ShowRows()
    {
        foreach (var (fields, show) in this.rows)
            show(fields.Any(this.drafts.ContainsKey));
    }

    void Done()
    {
        this.ShowRows();
        this.saved?.Invoke();
    }
}
