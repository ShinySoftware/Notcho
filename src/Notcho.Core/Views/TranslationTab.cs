using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Translation: the languages along the top (from, a swap button, into), then the text on the left and its
/// translation on the right, each with a button to read it aloud. The text is typed right in its card where
/// the panel can take the keyboard (<see cref="Platform.IPlatformUi.CanTypeInPanel"/>), else in the quick
/// entry popup; or pasted straight from the clipboard. Picking a language swaps the two cards for a grid of
/// every language, clicked to choose.
/// </summary>
/// <remarks>
/// Everything that changes here comes from <see cref="TranslationService.Changed"/>, which builds the tab
/// again - except while the text is being typed in it, when the translation is updated in place instead, so
/// the box keeps the keyboard.
/// </remarks>
sealed class TranslationTab : Grid, IDisposable
{
    const double TabHeight = 5 * 34 + 4 * 6;
    const double HeaderHeight = 26;
    const double PickerColumns = 6;
    const double CellHeight = 22;

    readonly TranslationService translation;
    readonly Action type;
    readonly Label translationBody = Ui.Label("", 13);
    /// <summary>The text box, where the panel takes the keyboard: Clear empties it directly, since the tab isn't built again while it's typed in.</summary>
    Editor? editor;
    readonly HorizontalStackLayout translationTools = new() { Spacing = 6, VerticalOptions = LayoutOptions.Center };

    public TranslationTab(TranslationService translation, Action type)
    {
        this.translation = translation;
        this.type = type;
        this.HeightRequest = TabHeight;
        this.RowSpacing = 8;
        this.RowDefinitions = [new RowDefinition(HeaderHeight), new RowDefinition(GridLength.Star)];

        if (translation.Picking != TranslationPicking.None)
        {
            this.BuildPicker();
            return;
        }

        this.Children.Add(this.Header().At(row: 0));
        var cards = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                this.OriginalCard().At(column: 0),
                this.TranslationCard().At(column: 1)
            }
        };
        this.Children.Add(cards.At(row: 1));
        this.translation.Changed += this.OnChanged;
    }

    /// <summary>While the text is typed here, nothing builds the tab again: the translation side follows in place.</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        if (this.translation.IsTyping)
            this.ShowTranslation();
    }

    public void Dispose() => this.translation.Changed -= this.OnChanged;

    /// <summary>From, swap, into; and who the text goes to, since it leaves the computer.</summary>
    View Header()
    {
        var from = this.translation.From;
        var fromName = from == TranslationLanguage.Auto && this.translation.Detected is { } found ? $"{found.Name} (detected)" : from.Name;
        var fromChip = Ui.Chip(fromName, () => this.translation.SetPicking(TranslationPicking.From), symbol: from == TranslationLanguage.Auto ? "sparkles" : "chevron.down");
        SemanticProperties.SetDescription(fromChip, $"Translate from {fromName}. Change");

        var canSwap = this.translation.OriginalLanguage is { } original && original.Code != this.translation.To.Code;
        var swap = Ui.SymbolButton("arrow.left.arrow.right", this.translation.Swap, 13, canSwap ? Ui.Text : Ui.Tertiary, "Swap languages", Ui.Raised);
        swap.Opacity = canSwap ? 1 : 0.5;

        var toChip = Ui.Chip(this.translation.To.Name, () => this.translation.SetPicking(TranslationPicking.To), tint: Ui.Teal, symbol: "chevron.down");
        SemanticProperties.SetDescription(toChip, $"Translate into {this.translation.To.Name}. Change");

        var languages = new HorizontalStackLayout { Spacing = 8, Children = { fromChip, swap, toChip } };
        var engine = Ui.Label($"Sent to {this.translation.EngineName}", 10, color: Ui.Tertiary);
        engine.HorizontalTextAlignment = TextAlignment.End;
        SemanticProperties.SetDescription(engine, $"The text is sent to {this.translation.EngineName} to translate");

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { languages.At(column: 0), engine.CenteredVertically().At(column: 1) }
        };
    }

    View OriginalCard()
    {
        var text = this.translation.Text;
        var empty = String.IsNullOrWhiteSpace(text);
        var language = this.translation.OriginalLanguage?.Name ?? "Original";
        var caption = this.translation.Truncated ? $"{language} · first {TranslationService.MaxLength:N0} characters" : language;

        var inPanel = Ui.Platform.CanTypeInPanel;
        View body = inPanel ? this.Editor() : Text(empty ? "Type or paste something to translate." : text, empty ? Ui.Tertiary : Ui.Text);

        var tools = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (!inPanel)
            tools.Children.Add(Ui.Chip(empty ? "Type…" : "Edit…", this.type, symbol: "keyboard"));
        var paste = Ui.Chip("Paste", this.translation.Paste, symbol: "doc.on.clipboard");
        SemanticProperties.SetDescription(paste, "Paste from the clipboard and translate");
        tools.Children.Add(paste);
        // Whisper without its model yet: the button goes to Settings, and shows the download while there is one.
        var speech = this.translation.Speech;
        if (this.translation.CanDictate && speech.NeedsModel && !this.translation.IsDictating)
        {
            tools.Children.Add(SpeechNote.Chip(speech));
        }
        // Dictation off: the button says so and goes to the setting, rather than failing when pressed; on macOS,
        // Whisper can listen instead.
        else if (this.translation.CanDictate && !speech.IsWhisper && Dictation.IsOff && !this.translation.IsDictating)
        {
            var off = Ui.Chip("Dictation off", () => Ui.Platform.OpenDictationSettings(), tint: Ui.Orange, symbol: "mic.slash.fill");
            ToolTipProperties.SetText(off, Dictation.Note);
            tools.Children.Add(off);
            if (OperatingSystem.IsMacOS())
            {
                var whisper = Ui.Chip("Whisper", () =>
                {
                    speech.Use(SpeechEngine.Whisper);
                    if (!speech.Models.IsSelectedReady)
                        SpeechNote.OpenSettings?.Invoke();
                }, tint: Ui.Teal, symbol: "waveform");
                ToolTipProperties.SetText(whisper, "Use Whisper instead: it runs on this Mac and doesn't need Dictation.");
                tools.Children.Add(whisper);
            }
        }
        else if (this.translation.CanDictate)
        {
            var dictating = this.translation.IsDictating;
            tools.Children.Add(Ui.Chip(dictating ? "Stop" : "Speak", () => _ = this.translation.ToggleDictationAsync(),
                selected: dictating, tint: Ui.Red, symbol: dictating ? "stop.fill" : "mic.fill"));
        }
        // Always there with a text box, which can be typed into without the tab being built again to show it.
        if (!empty || inPanel)
            tools.Children.Add(Ui.SymbolButton("xmark", this.ClearText, 11, Ui.Secondary, "Clear"));

        return this.Card(caption, Ui.Secondary, body, tools, empty ? null : TranslationSide.Original);
    }

    /// <summary>
    /// The text, typed right here: every change goes to the service, which translates once typing pauses. While
    /// it has the keyboard the panel stays open, and the tab isn't built again under it.
    /// </summary>
    /// <summary>Empties the text box (which the service can't reach) as well as the text and its translation.</summary>
    void ClearText()
    {
        if (this.editor != null)
        {
            this.editor.Text = "";
            this.editor.Unfocus();
        }
        this.translation.Clear();
    }

    Editor Editor()
    {
        var editor = this.editor = new Editor
        {
            AutomationId = "translation-editor",
            Text = this.translation.Text,
            Placeholder = this.translation.From == TranslationLanguage.Auto
                ? "Click and type, or paste, in any language."
                : $"Click and type, or paste, in {this.translation.From.Name}.",
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent,
            MaxLength = TranslationService.MaxLength
        };
        editor.TextChanged += (_, e) => this.translation.SetText(e.NewTextValue);
        editor.Focused += (_, _) => this.translation.SetTyping(true);
        editor.Unfocused += (_, _) => this.translation.SetTyping(false);
        editor.Loaded += (_, _) => Ui.Platform.AllowTyping(editor, true, () =>
        {
            editor.Unfocus();
            this.translation.SetTyping(false);
        });
        editor.Unloaded += (_, _) =>
        {
            Ui.Platform.AllowTyping(editor, false);
            this.translation.SetTyping(false);
        };
        return editor;
    }

    static Label Text(string text, Color color)
    {
        var body = Ui.Label(text, 13, color: color);
        body.MaxLines = -1;
        body.LineBreakMode = LineBreakMode.WordWrap;
        body.VerticalTextAlignment = TextAlignment.Start;
        return body;
    }

    View TranslationCard()
    {
        this.translationBody.MaxLines = -1;
        this.translationBody.LineBreakMode = LineBreakMode.WordWrap;
        this.translationBody.VerticalTextAlignment = TextAlignment.Start;
        this.ShowTranslation();
        // Spoken from here only once it's built again after typing: a speak button coming and going under the
        // pointer while typing would be more distracting than useful.
        var ready = this.translation.Translation != null && !this.translation.IsBusy;
        return this.Card(this.translation.To.Name, Ui.Teal, this.translationBody, this.translationTools, ready ? TranslationSide.Translation : null);
    }

    /// <summary>The translation side's text and buttons, from the service now: when built, and in place while typing.</summary>
    void ShowTranslation()
    {
        var problem = this.translation.Problem;
        var result = this.translation.Translation;
        var busy = this.translation.IsBusy;
        // While a new one is coming, the last translation stays, dimmed, rather than the card going blank.
        var (text, color) = busy ? (result ?? "Translating…", Ui.Tertiary)
            : problem != null ? (problem, Ui.Orange)
            : result != null ? (result, Ui.Text)
            : ("The translation shows here.", Ui.Tertiary);
        this.translationBody.Text = text;
        this.translationBody.TextColor = color;

        this.translationTools.Children.Clear();
        if (busy)
        {
            this.translationTools.Children.Add(new ActivityIndicator { IsRunning = true, Color = Ui.Teal, WidthRequest = 16, HeightRequest = 16, VerticalOptions = LayoutOptions.Center });
            this.translationTools.Children.Add(Ui.Label("Translating…", 11, color: Ui.Secondary).CenteredVertically());
            return;
        }
        var ready = result != null;
        if (ready)
        {
            this.translationTools.Children.Add(Ui.Chip("Copy", this.translation.CopyTranslation, selected: true, tint: Ui.Teal, symbol: "doc.on.doc"));
            // Here as well as the card's corner: these follow the translation in place, even while typing.
            if (this.translation.CanSpeak)
            {
                var speaking = this.translation.Speaking == TranslationSide.Translation;
                this.translationTools.Children.Add(Ui.Chip(speaking ? "Stop" : "Listen", () => _ = this.translation.SpeakAsync(TranslationSide.Translation),
                    selected: speaking, tint: Ui.Orange, symbol: speaking ? "stop.fill" : "speaker.wave.2.fill"));
            }
        }
        else if (problem != null && !String.IsNullOrWhiteSpace(this.translation.Text))
            this.translationTools.Children.Add(Ui.Chip("Try again", this.translation.TranslateNow, symbol: "arrow.clockwise"));
    }

    /// <summary>A side: its language over the text, its buttons along the bottom, and a speak button where the head can read aloud.</summary>
    Border Card(string caption, Color tint, View body, View tools, TranslationSide? speakable)
    {
        var top = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(caption, tint).CenteredVertically().At(column: 0) }
        };
        if (speakable is { } side && this.translation.CanSpeak)
        {
            var speaking = this.translation.Speaking == side;
            var speak = Ui.SymbolButton(speaking ? "stop.fill" : "speaker.wave.2.fill", () => _ = this.translation.SpeakAsync(side), 12, speaking ? Ui.Orange : tint,
                speaking ? "Stop reading aloud" : side == TranslationSide.Original ? "Read the original aloud" : "Read the translation aloud",
                padding: new Thickness(4));
            top.Children.Add(speak.At(column: 1));
        }

        var grid = new Grid
        {
            RowSpacing = 6,
            RowDefinitions = [new RowDefinition(20), new RowDefinition(GridLength.Star), new RowDefinition(HeaderHeight)],
            Children =
            {
                top.At(row: 0),
                // A label scrolls when it's long; a text box scrolls itself.
                (body is Label ? new ScrollView { Content = body } : body).At(row: 1),
                tools.At(row: 2)
            }
        };
        return Ui.Card(grid, new Thickness(12, 8));
    }

    /// <summary>Every language, for the side being picked; the one it is now lit.</summary>
    void BuildPicker()
    {
        var from = this.translation.Picking == TranslationPicking.From;
        var current = from ? this.translation.From : this.translation.To;
        var tint = from ? Ui.Text : Ui.Teal;

        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(from ? "Translate from" : "Translate into").CenteredVertically().At(column: 0),
                Ui.Chip("Done", () => this.translation.SetPicking(TranslationPicking.None)).At(column: 1)
            }
        };
        this.Children.Add(header.At(row: 0));

        var languages = from ? TranslationLanguage.Sources : TranslationLanguage.All;
        var grid = new Grid { RowSpacing = 4, ColumnSpacing = 4, VerticalOptions = LayoutOptions.Start };
        for (var c = 0; c < PickerColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var rows = (int)Math.Ceiling(languages.Count / PickerColumns);
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition(CellHeight));
        for (var i = 0; i < languages.Count; i++)
            grid.Children.Add(this.LanguageCell(languages[i], languages[i] == current, tint).At(row: i / (int)PickerColumns, column: i % (int)PickerColumns));
        this.Children.Add(grid.At(row: 1));
    }

    View LanguageCell(TranslationLanguage language, bool selected, Color tint)
    {
        var label = Ui.Label(language.Name, 11, bold: selected, color: selected ? Colors.Black : Ui.Text);
        label.HorizontalTextAlignment = TextAlignment.Center;
        return new Border
        {
            AutomationId = $"language-{language.Code}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            BackgroundColor = selected ? tint : Ui.Raised,
            Padding = new Thickness(4, 0),
            Content = label
        }.Pressable(() => this.translation.Choose(language));
    }
}
