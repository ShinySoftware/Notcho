using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Polls: the audience view's polls, made before the talk and kept (see <see cref="PollLibrary"/>). New poll,
/// then a section for each in the order they'll be asked: its question, its options two to a row, whether it's ready, and
/// Up, Down, Duplicate and Delete (a second tap to confirm, as a mode's Delete). Typing saves a moment after it pauses
/// without building the page again, so the box being typed in keeps the keyboard; the notch never takes the keyboard, so
/// this is where polls are written.
/// </summary>
sealed class PollsPage : ChipSettingsPage
{
    /// <summary>Settings opens on it by this, from the audience card's Edit polls.</summary>
    public const string PageId = "Polls";

    /// <summary>The poll waiting for its Delete to be confirmed, across the rebuild that asks.</summary>
    static string? confirming;

    readonly PollLibrary polls;
    readonly PresenterShowService shows;
    readonly PollsPageLocalized l;

    /// <summary>Saves for edits still waiting on their pause: run before the page is built again or Settings closes.</summary>
    readonly List<Action> pending = [];
    SettingsPageHost page = null!;

    public PollsPage(PollLibrary polls, PresenterShowService shows, PollsPageLocalized l)
    {
        this.polls = polls;
        this.shows = shows;
        this.l = l;
    }

    public override string Id => PageId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    public override string? Symbol => "chart.bar.fill";
    public override int Order => 26;

    // The audience view follows Notcho's own slide show, so its polls are only offered where that runs.
    public override bool IsShown => this.shows.CanPresent;

    public override void Flush()
    {
        foreach (var save in this.pending)
            save();
    }

    public override void Disappearing() => confirming = null;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        this.pending.Clear();
        var all = this.polls.Polls;
        var intro = Section(this.l.PollsTitle, all.Count == 0 ? this.l.NoPolls : this.l.PollsFooter);
        intro.Cells.Add(Button(this.l.NewPoll, () => this.Changed(() => this.polls.Add())));
        sections.Add(intro);
        for (var i = 0; i < all.Count; i++)
            sections.Add(this.PollSection(all[i], i, all.Count));
    }

    TableSection PollSection(SavedPoll poll, int index, int count)
    {
        var id = poll.Id;
        var section = Section(this.l.NumberedFormat(index + 1, poll.Title.Length > 0 ? poll.Title : this.l.Untitled), null);
        var status = new LabelCell { IsSelectable = false };
        this.ShowStatus(status, poll);

        section.Cells.Add(DebouncedEntry(this.l.Question, poll.Question, this.l.QuestionPlaceholder, text =>
        {
            this.polls.SetQuestion(id, text);
            this.ShowStatus(status, this.polls.Find(id));
        }));
        section.Cells.Add(this.OptionsCell(poll, status));
        section.Cells.Add(status);

        var actions = new List<View>();
        if (index > 0)
            actions.Add(Chip(this.l.MoveUp, () => this.Changed(() => this.polls.Move(id, -1)), false, Ui.Blue, "chevron.up"));
        if (index < count - 1)
            actions.Add(Chip(this.l.MoveDown, () => this.Changed(() => this.polls.Move(id, 1)), false, Ui.Blue, "chevron.down"));
        actions.Add(Chip(this.l.Duplicate, () => this.Changed(() => this.polls.Duplicate(id)), symbol: "doc.on.doc"));
        if (confirming != id)
            actions.Add(Chip(this.l.Delete, () => this.Changed(() => confirming = id), symbol: "trash"));
        if (confirming == id)
        {
            actions.Add(Chip(this.l.DeleteConfirm, () => this.Changed(() =>
            {
                confirming = null;
                this.polls.Delete(id);
            }), selected: true, tint: Ui.Red, symbol: "trash.fill"));
            actions.Add(Chip(this.l.Keep, () => this.Changed(() => confirming = null)));
        }
        section.Cells.Add(new CustomCell { IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(0, 6), WidthRequest = CellContentWidth, Content = ChipRows(actions) } });
        return section;
    }

    /// <summary>
    /// The six option boxes, two to a row, each in its own place: an empty one is left out when the poll's asked, so
    /// options can be filled in any order.
    /// </summary>
    CustomCell OptionsCell(SavedPoll poll, LabelCell status)
    {
        var id = poll.Id;
        const double spacing = 8;
        var grid = new Grid
        {
            ColumnSpacing = spacing,
            RowSpacing = spacing,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)]
        };
        for (var row = 0; row < AudienceRoom.MaxOptions / 2; row++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < AudienceRoom.MaxOptions; i++)
        {
            var at = i;
            var value = at < poll.Options.Count ? poll.Options[at] : "";
            var box = this.OptionBox(value, this.l.OptionFormat(at + 1), text =>
            {
                this.polls.SetOption(id, at, text);
                this.ShowStatus(status, this.polls.Find(id));
            });
            grid.Children.Add(box.At(row: at / 2, column: at % 2));
        }
        var content = new VerticalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(0, 8),
            WidthRequest = CellContentWidth,
            Children = { Ui.Label(this.l.Options, 14), grid }
        };
        return new CustomCell { IsSelectable = false, CustomContent = content };
    }

    /// <summary>One option's box: saved once typing pauses, when Return is pressed, and when it's left.</summary>
    Entry OptionBox(string value, string placeholder, Action<string> save)
    {
        var entry = new Entry
        {
            Text = value,
            Placeholder = placeholder,
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Ui.Surface
        };
        var edits = 0;
        var saved = value;
        void Save()
        {
            var text = (entry.Text ?? "").Trim();
            if (text == saved)
                return;
            saved = text;
            save(text);
        }
        this.pending.Add(Save);
        entry.TextChanged += (_, _) =>
        {
            var edit = ++edits;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(700), () =>
            {
                if (edit == edits)
                    Save();
            });
        };
        entry.Completed += (_, _) => Save();
        entry.Unfocused += (_, _) =>
        {
            edits++;
            Save();
        };
        return entry;
    }

    /// <summary>Whether the poll can be asked, or what it still needs; kept up to date as it's typed.</summary>
    void ShowStatus(LabelCell status, SavedPoll? poll)
    {
        var problem = poll?.Problem ?? PollProblem.NoQuestion;
        status.Title = problem switch
        {
            PollProblem.None => this.l.ReadyFormat(poll!.Choices.Count),
            PollProblem.NoQuestion => this.l.NeedsQuestion,
            PollProblem.TooFewOptions => this.l.NeedsOptions,
            _ => this.l.TooLongFormat(AudienceRoom.MaxPollQuestion, AudienceRoom.MaxOption)
        };
        status.TitleColor = problem == PollProblem.None ? Ui.Secondary : Ui.Orange;
        status.IconSource = problem == PollProblem.None
            ? Ui.SymbolSource("checkmark.circle.fill", 16, Ui.Green)
            : Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange);
    }

    /// <summary>A change that adds, removes or moves sections: what's being typed is saved first, and the page built again after.</summary>
    void Changed(Action change)
    {
        this.Flush();
        change();
        this.page.RebuildPage();
    }
}
