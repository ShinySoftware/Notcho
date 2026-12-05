using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Typing the Post tab's post where the panel can't take the keyboard: in the shared quick entry popup (see
/// <see cref="EntryWindow"/>), a box several lines tall with a chip per person under it that adds their
/// @Alias where the cursor is. The tab follows as it's typed. Escape or clicking away closes it, keeping the post.
/// </summary>
[Singleton]
public sealed class PostEntry
{
    readonly IQuickEntryService quickEntry;
    readonly PostService post;
    readonly PostEntryLocalized l;

    public PostEntry(IQuickEntryService quickEntry, PostService post, Notcho.Services.PostEntryLocalized l)
    {
        this.l = l;
        this.quickEntry = quickEntry;
        this.post = post;
    }

    public void Show() => EntryWindow.Show(this.quickEntry, 560, this.Form);

    View Form()
    {
        var editor = new Editor
        {
            AutomationId = "post-entry-editor",
            Text = this.post.Text,
            Placeholder = this.l.Placeholder,
            FontSize = 14,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Ui.Raised,
            HeightRequest = 140
        };
        editor.TextChanged += (_, e) => this.post.SetText(e.NewTextValue);
        editor.Loaded += (_, _) => editor.Dispatcher.Dispatch(() => editor.Focus());

        var people = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var person in this.post.People)
        {
            var chip = Ui.Chip("@" + person.Alias, () => Insert(editor, person), id: $"entry-mention-{person.Alias}");
            chip.Margin = new Thickness(0, 0, 6, 6);
            ToolTipProperties.SetText(chip, person.Name);
            people.Children.Add(chip);
        }

        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Clear, () => editor.Text = "", symbol: "xmark"),
                Ui.Chip(this.l.Done, this.quickEntry.Hide, selected: true, tint: Ui.Blue, symbol: "checkmark")
            }
        };

        var stack = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(18, 16),
            BackgroundColor = Ui.Surface,
            Children = { Ui.Caption(this.l.Post), editor }
        };
        if (people.Children.Count > 0)
        {
            stack.Children.Add(Ui.Caption(this.l.Mention));
            stack.Children.Add(people);
        }
        stack.Children.Add(buttons);
        return stack;
    }

    /// <summary>Adds the person's @Alias where the cursor is, with a space either side where it needs one.</summary>
    static void Insert(Editor editor, PostPerson person)
    {
        var text = editor.Text ?? "";
        var at = Math.Clamp(editor.CursorPosition, 0, text.Length);
        var before = at > 0 && !Char.IsWhiteSpace(text[at - 1]) ? " " : "";
        var mention = before + "@" + person.Alias + " ";
        editor.Text = text.Insert(at, mention);
        editor.CursorPosition = at + mention.Length;
        editor.Focus();
    }
}
