using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Links to add to the Episode queue, typed or pasted into the shared quick entry popup (the notch never takes the
/// keyboard, see <see cref="EntryWindow"/>): as many as wanted, a line each, a YouTube video's,
/// playlist's or channel's, or one straight to an audio or video file (another site's page is turned away when it's
/// downloaded). Opens with what's on the clipboard when it's links. Add puts them in the queue (Return is a new
/// line, for the next link); Escape or clicking away adds nothing.
/// </summary>
[Singleton]
public sealed class EpisodeLinkEntry(IQuickEntryService quickEntry, EpisodeService episodes, IClipboard clipboard, Notcho.Services.EpisodeLinkEntryLocalized l)
{
    public void Show() => _ = this.ShowAsync();

    async Task ShowAsync()
    {
        var pasted = clipboard.HasText ? await clipboard.GetTextAsync() : null;
        var links = EpisodeText.Links(pasted);
        EntryWindow.Show(quickEntry, 560, () => this.Form(links.Count > 0 ? String.Join('\n', links) : ""));
    }

    View Form(string start)
    {
        var editor = new Editor
        {
            AutomationId = "episode-links",
            Text = start,
            Placeholder = l.Placeholder,
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Ui.Raised,
            HeightRequest = 110
        };
        editor.Loaded += (_, _) => editor.Dispatcher.Dispatch(() => editor.Focus());

        var note = Ui.Label(l.Note, 10, color: Ui.Tertiary);
        note.MaxLines = 3;
        note.LineBreakMode = LineBreakMode.WordWrap;

        void Add()
        {
            episodes.AddLinks(editor.Text);
            quickEntry.Hide();
        }

        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(l.Cancel, quickEntry.Hide, symbol: "xmark"),
                Ui.Chip(l.Add, Add, selected: true, tint: Ui.Pink, symbol: "plus")
            }
        };

        return new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(18, 16),
            BackgroundColor = Ui.Surface,
            Children =
            {
                Ui.Caption(l.Title),
                editor,
                note,
                buttons
            }
        };
    }
}
