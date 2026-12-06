using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Typing (or pasting) the text to translate. The notch never takes the keyboard, so it's typed into the
/// shared quick entry popup (see <see cref="EntryWindow"/>): a box several lines tall, with the translation
/// under it as it arrives. It translates as typing pauses; Translate does it at once and closes the popup.
/// Escape or clicking away closes it, keeping what's typed.
/// </summary>
[Singleton]
public sealed class TranslationEntry
{
    readonly IQuickEntryService quickEntry;
    readonly TranslationService translation;
    readonly TranslationEntryLocalized l;

    public TranslationEntry(IQuickEntryService quickEntry, TranslationService translation, Notcho.Services.TranslationEntryLocalized l)
    {
        this.l = l;
        this.quickEntry = quickEntry;
        this.translation = translation;
    }

    public void Show() => EntryWindow.Show(this.quickEntry, 560, this.Form);

    View Form()
    {
        var editor = new Editor
        {
            AutomationId = "translation-editor",
            Text = this.translation.Text,
            Placeholder = this.translation.From == TranslationLanguage.Auto
                ? this.l.PlaceholderAny
                : this.l.PlaceholderFromFormat(this.translation.From.Name),
            FontSize = 14,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Ui.Raised,
            MaxLength = TranslationService.MaxLength,
            HeightRequest = 120
        };
        editor.TextChanged += (_, e) => this.translation.SetText(e.NewTextValue);
        editor.Loaded += (_, _) => editor.Dispatcher.Dispatch(() => editor.Focus());

        var heading = Ui.Caption(this.l.IntoFormat(this.translation.To.Name));
        var result = Ui.Label("", 13, color: Ui.Secondary);
        result.MaxLines = 6;
        result.LineBreakMode = LineBreakMode.WordWrap;

        // The translation as it arrives, updated in place while the popup is open.
        void Refresh()
        {
            result.Text = this.translation.IsTranslating
                ? this.l.Translating
                : this.translation.Problem ?? this.translation.Translation ?? this.l.ShowsHere;
            result.TextColor = this.translation.Problem != null ? Ui.Orange : this.translation.Translation != null && !this.translation.IsTranslating ? Ui.Text : Ui.Secondary;
        }
        EventHandler changed = (_, _) => Refresh();
        EventHandler? closed = null;
        closed = (_, _) =>
        {
            this.translation.Changed -= changed;
            this.quickEntry.Closed -= closed;
        };
        this.translation.Changed += changed;
        this.quickEntry.Closed += closed;
        Refresh();

        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Clear, () =>
                {
                    editor.Text = "";
                    this.translation.Clear();
                }, symbol: "xmark"),
                Ui.Chip(this.l.Translate, () =>
                {
                    this.translation.SetText(editor.Text, now: true);
                    this.quickEntry.Hide();
                }, selected: true, tint: Ui.Teal, symbol: "translate")
            }
        };

        var privacy = Ui.Label(this.l.SentToFormat(this.translation.EngineName), 10, color: Ui.Tertiary);

        return new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(18, 16),
            BackgroundColor = Ui.Surface,
            Children =
            {
                Ui.Caption(this.translation.From == TranslationLanguage.Auto ? this.l.Translate : this.l.TranslateFromFormat(this.translation.From.Name)),
                editor,
                heading,
                result,
                new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children = { privacy.CenteredVertically().At(column: 0), buttons.At(column: 1) }
                }
            }
        };
    }
}
