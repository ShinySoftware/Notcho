using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Post: a chip per network along the top (X, Bluesky, LinkedIn, Facebook, Discord), each with the post's length
/// as that network counts it out of the most it takes, then the post as written on the left - <c>@Alias</c> for the people in Settings - and on
/// the right the post as the chosen network needs it, with Copy, to paste there. The post is typed right in
/// its card where the panel can take the keyboard (<see cref="Platform.IPlatformUi.CanTypeInPanel"/>), else in
/// the quick entry popup; or pasted from the clipboard. Mention swaps the cards for the people, clicked to add one.
/// </summary>
/// <remarks>
/// Everything that changes here comes from <see cref="PostService.Changed"/>, which builds the tab again -
/// except while the post is typed in it, when the right-hand side follows in place, so the box keeps the keyboard.
/// </remarks>
sealed class PostTab : Grid, IDisposable
{
    const double TabHeight = 5 * 34 + 4 * 6;
    /// <summary>How much taller the panel can drag it: a long post's worth, before the screen runs out anyway.</summary>
    const double MaxExtraHeight = 480;
    const double HeaderHeight = 26;
    const double ChipsHeight = 34;
    const int PickerColumns = 4;
    const double CellHeight = 36;

    readonly PostService post;
    readonly PostTabLocalized l;
    readonly Action type;
    /// <summary>Opens Settings at Post, for the people a post can mention.</summary>
    readonly Action openSettings;
    readonly Label preview = Ui.Label("", 13);
    /// <summary>Each network's chip and the count on it, which follow the post in place while it's typed.</summary>
    readonly Dictionary<PostPlatform, (Border Chip, Label Count)> chips = [];
    readonly HorizontalStackLayout previewTools = new() { Spacing = 6, VerticalOptions = LayoutOptions.Center };
    /// <summary>The text box, where the panel takes the keyboard: actions that build the tab again take its focus first.</summary>
    Editor? editor;

    public PostTab(PostService post, Action type, Action openSettings, PostTabLocalized l)
    {
        this.post = post;
        this.l = l;
        this.type = type;
        this.openSettings = openSettings;
        this.HeightRequest = TabHeight;
        this.RowSpacing = 8;
        // Dragged taller, the cards take the room: the box to write in and the network's side grow together.
        GrowingList.Attach(this, () => MaxExtraHeight, extra =>
        {
            this.HeightRequest = TabHeight + extra;
            return extra;
        });
        if (post.Picking)
        {
            this.RowDefinitions = [new RowDefinition(HeaderHeight), new RowDefinition(GridLength.Star)];
            this.BuildPicker();
            return;
        }

        this.RowDefinitions = [new RowDefinition(ChipsHeight), new RowDefinition(GridLength.Star)];

        this.Children.Add(this.Header().At(row: 0));
        var cards = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                this.DraftCard().At(column: 0),
                this.PreviewCard().At(column: 1)
            }
        };
        this.Children.Add(cards.At(row: 1));
        this.post.Changed += this.OnChanged;
    }

    /// <summary>While the post is typed here, nothing builds the tab again: the network's side follows in place.</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        if (this.post.IsTyping)
            this.ShowPreview();
    }

    public void Dispose()
    {
        this.post.Changed -= this.OnChanged;
        // As on Unloaded, which a head may not send when the panel swaps the tab out: the panel lets go of the keyboard.
        if (this.editor is { } editor)
        {
            Ui.Platform.AllowTyping(editor, false);
            this.post.SetTyping(false);
        }
    }

    /// <summary>The chips' colours, light enough for the black text on a chosen one.</summary>
    public static Color Tint(PostPlatform platform) => platform switch
    {
        PostPlatform.X => Ui.Text,
        PostPlatform.Bluesky => Color.FromArgb("#1185FE"),
        PostPlatform.LinkedIn => Ui.Teal,
        PostPlatform.Facebook => Color.FromArgb("#7EA6FF"),
        _ => Color.FromArgb("#949CF7")
    };

    /// <summary>Takes the keyboard from the text box, so what follows builds the tab again.</summary>
    void Act(Action action)
    {
        this.editor?.Unfocus();
        this.post.SetTyping(false);
        action();
    }

    /// <summary>A chip per network, side by side, each with the post's length there out of the most it takes.</summary>
    View Header()
    {
        var grid = new Grid { ColumnSpacing = 6 };
        foreach (var platform in Enum.GetValues<PostPlatform>())
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.Children.Add(this.NetworkChip(platform).At(column: grid.ColumnDefinitions.Count - 1));
        }
        return grid;
    }

    /// <summary>The network's name over its count, "used / limit", or how far over when the post is too long.</summary>
    Border NetworkChip(PostPlatform platform)
    {
        var selected = platform == this.post.Platform;
        var tint = Tint(platform);
        var name = Ui.Label(PostText.Name(platform), 12, bold: true, color: selected ? Colors.Black : tint);
        var count = Ui.Label("", 10, color: selected ? Colors.Black : Ui.Secondary);
        var chip = new Border
        {
            AutomationId = $"post-{platform}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = selected ? tint : Ui.Raised,
            Padding = new Thickness(10, 0),
            Content = new HorizontalStackLayout
            {
                Spacing = 7,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    NetworkLogo.View(platform, 16, selected ? Colors.Black : tint),
                    new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { name, count } }
                }
            }
        };
        this.chips[platform] = (chip, count);
        return chip.Pressable(() => this.Act(() => this.post.Choose(platform)));
    }

    /// <summary>Every chip's count, from the service now.</summary>
    void ShowCounts()
    {
        foreach (var (platform, (chip, count)) in this.chips)
        {
            var used = this.post.CountOn(platform);
            var limit = PostText.Limit(platform);
            var over = used > limit;
            var selected = platform == this.post.Platform;
            count.Text = over
                ? this.l.OverShortFormat((used - limit).ToString("N0"))
                : this.l.CountFormat(used.ToString("N0"), limit.ToString("N0"));
            count.FontAttributes = over ? FontAttributes.Bold : FontAttributes.None;
            count.TextColor = selected ? Colors.Black : over ? Ui.Red : used >= limit * 0.9 ? Ui.Orange : Ui.Secondary;
            var name = PostText.Name(platform);
            var left = over
                ? this.l.OverFormat((used - limit).ToString("N0"), name)
                : this.l.LeftFormat((limit - used).ToString("N0"), name);
            SemanticProperties.SetDescription(chip, $"{this.l.ShowForFormat(name)}. {left}");
        }
    }

    View DraftCard()
    {
        var text = this.post.Text;
        var empty = String.IsNullOrWhiteSpace(text);
        var inPanel = Ui.Platform.CanTypeInPanel;
        View body = inPanel ? this.Editor() : Text(empty ? this.l.WriteOnce : text, empty ? Ui.Tertiary : Ui.Text);

        var tools = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (!inPanel)
            tools.Children.Add(Ui.Chip(empty ? this.l.Type : this.l.Edit, this.type, symbol: "keyboard"));
        var mention = Ui.Chip(this.l.Mention, () => this.Act(() => this.post.SetPicking(true)), symbol: "at");
        SemanticProperties.SetDescription(mention, this.l.MentionHint);
        tools.Children.Add(mention);
        var paste = Ui.Chip(this.l.Paste, () => this.Act(this.post.Paste), symbol: "doc.on.clipboard");
        SemanticProperties.SetDescription(paste, this.l.PasteHint);
        tools.Children.Add(paste);
        if (!empty || inPanel)
            tools.Children.Add(Ui.SymbolButton("xmark", this.ClearText, 11, Ui.Secondary, this.l.Clear));

        return Card(this.l.Post, Ui.Secondary, body, tools);
    }

    /// <summary>Empties the text box (which the service can't reach) as well as the post.</summary>
    void ClearText()
    {
        if (this.editor != null)
        {
            this.editor.Text = "";
            this.editor.Unfocus();
        }
        this.post.SetTyping(false);
        this.post.Clear();
    }

    /// <summary>
    /// The post, typed right here: every change goes to the service, and the network's side follows. While it
    /// has the keyboard the panel stays open, and the tab isn't built again under it.
    /// </summary>
    Editor Editor()
    {
        var editor = this.editor = new Editor
        {
            AutomationId = "post-editor",
            Text = this.post.Text,
            Placeholder = this.l.Placeholder,
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent
        };
        editor.TextChanged += (_, e) => this.post.SetText(e.NewTextValue);
        editor.Focused += (_, _) => this.post.SetTyping(true);
        editor.Unfocused += (_, _) => this.post.SetTyping(false);
        editor.Loaded += (_, _) => Ui.Platform.AllowTyping(editor, true, () =>
        {
            editor.Unfocus();
            this.post.SetTyping(false);
        });
        editor.Unloaded += (_, _) =>
        {
            Ui.Platform.AllowTyping(editor, false);
            this.post.SetTyping(false);
        };
        return editor;
    }

    View PreviewCard()
    {
        this.preview.MaxLines = -1;
        this.preview.LineBreakMode = LineBreakMode.WordWrap;
        this.preview.VerticalTextAlignment = TextAlignment.Start;
        this.ShowPreview();
        var platform = this.post.Platform;
        return Card(PostText.Name(platform), Tint(platform), this.preview, this.previewTools);
    }

    /// <summary>The network's side - the post as it needs it, its length, Copy - from the service now: when built, and in place while typing.</summary>
    void ShowPreview()
    {
        var platform = this.post.Platform;
        var rendered = this.post.Rendered;
        var empty = String.IsNullOrWhiteSpace(rendered);
        this.preview.Text = empty ? this.l.ShowsHereFormat(PostText.Name(platform)) : rendered;
        this.preview.TextColor = empty ? Ui.Tertiary : Ui.Text;

        this.ShowCounts();

        this.previewTools.Children.Clear();
        if (empty)
            return;
        var copied = this.post.Copied == platform;
        this.previewTools.Children.Add(Ui.Chip(copied ? this.l.Copied : this.l.Copy, this.post.Copy, selected: true, tint: Tint(platform), symbol: copied ? "checkmark" : "doc.on.doc"));
        // LinkedIn and Facebook only link a mention picked from their typeahead: the names are there to type @ before.
        var byName = platform is PostPlatform.LinkedIn or PostPlatform.Facebook;
        if (byName && PostText.Mentioned(this.post.Text, this.post.People).Count > 0)
        {
            var note = Ui.Label(this.l.TagThereFormat(PostText.Name(platform)), 10, color: Ui.Tertiary);
            ToolTipProperties.SetText(note, this.l.TagThereHintFormat(PostText.Name(platform)));
            this.previewTools.Children.Add(note.CenteredVertically());
        }
    }

    static Label Text(string text, Color color)
    {
        var body = Ui.Label(text, 13, color: color);
        body.MaxLines = -1;
        body.LineBreakMode = LineBreakMode.WordWrap;
        body.VerticalTextAlignment = TextAlignment.Start;
        return body;
    }

    /// <summary>A side: its caption over the text, its buttons along the bottom.</summary>
    static Border Card(string caption, Color tint, View body, View tools)
    {
        var grid = new Grid
        {
            RowSpacing = 6,
            RowDefinitions = [new RowDefinition(20), new RowDefinition(GridLength.Star), new RowDefinition(HeaderHeight)],
            Children =
            {
                Ui.Caption(caption, tint).CenteredVertically().At(row: 0),
                // A label scrolls when it's long; a text box scrolls itself.
                (body is Label ? new ScrollView { Content = body } : body).At(row: 1),
                tools.At(row: 2)
            }
        };
        return Ui.Card(grid, new Thickness(12, 8));
    }

    /// <summary>Everyone in Settings, clicked to add their @Alias to the post.</summary>
    void BuildPicker()
    {
        var header = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(this.l.MentionSomeone).CenteredVertically().At(column: 0),
                Ui.Chip(this.l.People, this.openSettings, symbol: "person.crop.circle").At(column: 1),
                Ui.Chip(this.l.Done, () => this.post.SetPicking(false), selected: true).At(column: 2)
            }
        };
        this.Children.Add(header.At(row: 0));

        var people = this.post.People;
        if (people.Count == 0)
        {
            var message = Ui.Label(this.l.NoPeople, 12, color: Ui.Secondary);
            message.MaxLines = -1;
            message.LineBreakMode = LineBreakMode.WordWrap;
            message.HorizontalTextAlignment = TextAlignment.Center;
            message.VerticalOptions = LayoutOptions.Center;
            this.Children.Add(message.At(row: 1));
            return;
        }

        var grid = new Grid { RowSpacing = 4, ColumnSpacing = 4, VerticalOptions = LayoutOptions.Start };
        for (var c = 0; c < PickerColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var rows = (people.Count + PickerColumns - 1) / PickerColumns;
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition(CellHeight));
        for (var i = 0; i < people.Count; i++)
            grid.Children.Add(this.PersonCell(people[i]).At(row: i / PickerColumns, column: i % PickerColumns));
        this.Children.Add(new ScrollView { Content = grid }.At(row: 1));
    }

    View PersonCell(PostPerson person)
    {
        var alias = Ui.Label("@" + person.Alias, 12, bold: true);
        var name = Ui.Label(person.Name, 10, color: Ui.Secondary);
        return new Border
        {
            AutomationId = $"mention-{person.Alias}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(8, 2),
            Content = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { alias, name } }
        }.Pressable(() => this.post.Mention(person));
    }
}
