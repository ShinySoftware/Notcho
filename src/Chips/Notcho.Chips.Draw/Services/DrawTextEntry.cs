using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>Asks for the words the text tool writes; an interface so the service is tested without a window.</summary>
public interface IDrawTextAsk
{
    /// <summary>Asks, starting with <paramref name="start"/>; <paramref name="done"/> gets the words once added, never on cancel.</summary>
    void Ask(string? start, Action<string> done);
}

/// <summary>
/// The words for Draw's text tool, typed into the shared quick entry popup (the overlay never takes the keyboard, see
/// <see cref="EntryWindow"/>): a line or a few, the last ones written to start with. Return is a new line; Add puts
/// them on the tool, and Escape or clicking away writes nothing.
/// </summary>
[Singleton]
public sealed class DrawTextEntry(IQuickEntryService quickEntry, Notcho.Services.DrawTextEntryLocalized l) : IDrawTextAsk
{
    public void Ask(string? start, Action<string> done) => EntryWindow.Show(quickEntry, 480, () => this.Form(start ?? "", done));

    View Form(string start, Action<string> done)
    {
        var editor = new Editor
        {
            AutomationId = "draw-text",
            Text = start,
            Placeholder = l.Placeholder,
            FontSize = 15,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Ui.Raised,
            HeightRequest = 90
        };
        editor.Loaded += (_, _) => editor.Dispatcher.Dispatch(() => editor.Focus());

        void Add()
        {
            var words = editor.Text ?? "";
            quickEntry.Hide();
            if (DrawMarks.Lines(words).Count > 0)
                done(words);
        }

        var note = Ui.Label(l.Note, 10, color: Ui.Tertiary);
        note.MaxLines = 3;
        note.LineBreakMode = LineBreakMode.WordWrap;
        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(l.Cancel, quickEntry.Hide, symbol: "xmark"),
                Ui.Chip(l.Add, Add, selected: true, tint: Ui.Pink, symbol: "textformat")
            }
        };
        return new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(18, 16),
            BackgroundColor = Ui.Surface,
            Children = { Ui.Caption(l.Title), editor, note, buttons }
        };
    }
}
