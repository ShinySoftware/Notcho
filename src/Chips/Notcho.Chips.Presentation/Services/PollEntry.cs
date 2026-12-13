using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Making the audience view's poll. The notch never takes the keyboard, so it's a small form in the shared quick entry
/// popup (see <see cref="EntryWindow"/>): the question and up to six options, two of them needed. Create makes it ready
/// (people see it once it opens); Create and open opens it straight away. Save for later also keeps it with the polls
/// made before the talk (see <see cref="PollLibrary"/>), at the end of their list. Escape, Cancel or clicking away
/// closes it.
/// </summary>
[Singleton]
public sealed class PollEntry
{
    readonly IQuickEntryService quickEntry;
    readonly AudienceRoom room;
    readonly PollLibrary library;
    readonly PollEntryLocalized l;

    public PollEntry(IQuickEntryService quickEntry, AudienceRoom room, PollLibrary library, Notcho.Services.PollEntryLocalized l)
    {
        this.quickEntry = quickEntry;
        this.room = room;
        this.library = library;
        this.l = l;
    }

    /// <summary>Opens the form, empty: a new poll takes the place of the one there is.</summary>
    public void Show() => EntryWindow.Show(this.quickEntry, 460, this.Form);

    View Form()
    {
        var question = Field(this.l.QuestionPlaceholder, AudienceRoom.MaxPollQuestion);
        question.FontSize = 15;
        var options = Enumerable.Range(1, AudienceRoom.MaxOptions).Select(n => Field(this.l.OptionFormat(n), AudienceRoom.MaxOption)).ToList();
        var problem = Ui.Label("", 11, color: Ui.Red);
        problem.IsVisible = false;

        // Save for later: a chip that shows whether it's on, made again when it's tapped.
        var keep = false;
        var keepHolder = new ContentView { HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        void ShowKeep() => keepHolder.Content = Ui.Chip(this.l.SaveForLater, () =>
        {
            keep = !keep;
            ShowKeep();
        }, selected: keep, tint: Ui.Blue, symbol: keep ? "checkmark" : "plus");
        ShowKeep();

        void Create(bool open)
        {
            var made = this.room.CreatePoll(question.Text, options.Select(o => o.Text));
            if (made != PollProblem.None)
            {
                problem.Text = made switch
                {
                    PollProblem.NoQuestion => this.l.NeedsQuestion,
                    PollProblem.TooFewOptions => this.l.NeedsOptions,
                    _ => this.l.TooLongFormat(AudienceRoom.MaxPollQuestion, AudienceRoom.MaxOption)
                };
                problem.IsVisible = true;
                return;
            }
            if (open)
                this.room.OpenPoll();
            if (keep)
                this.library.Keep(question.Text, options.Select(o => o.Text));
            this.quickEntry.Hide();
        }

        question.Loaded += (_, _) => question.Dispatcher.Dispatch(() => question.Focus());

        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Cancel, this.quickEntry.Hide),
                Ui.Chip(this.l.Create, () => Create(false)),
                Ui.Chip(this.l.CreateAndOpen, () => Create(true), selected: true, symbol: "chart.bar.fill")
            }
        };

        var form = new VerticalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(18, 16),
            BackgroundColor = Ui.Surface,
            Children = { Ui.Caption(this.l.NewPoll), question }
        };
        foreach (var option in options)
            form.Children.Add(option);
        var hint = Ui.Label(this.l.Hint, 11, color: Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        hint.MaxLines = 3;
        form.Children.Add(hint);
        form.Children.Add(problem);
        form.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { keepHolder.At(column: 0), buttons.At(column: 1) }
        });
        return form;
    }

    static Entry Field(string placeholder, int length) => new()
    {
        Placeholder = placeholder,
        MaxLength = length,
        FontSize = 13,
        TextColor = Ui.Text,
        PlaceholderColor = Ui.Tertiary
    };
}
