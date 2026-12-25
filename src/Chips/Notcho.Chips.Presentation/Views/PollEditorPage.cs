using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The poll editor's page: the polls down the left in the order they're asked (a new one at the end), and the one picked on
/// the right: its question and options, how it runs (a time limit, how many options a phone may pick, changing a vote,
/// results hidden until it closes, a right answer), the slide it opens on, what the phones will see, and Ask now, Up, Down,
/// Duplicate and Delete.
/// </summary>
/// <remarks>
/// <para>
/// What's typed is kept only by Save (or Return in a box), as Settings keeps it; until then it's a draft, kept per poll
/// across the page being built again, so another poll can be looked at meanwhile. Everything else (chips, switches,
/// buttons) acts at once.
/// </para>
/// <para>Built again whole when the polls change (here, or by a sync), the box that had the keyboard given it back.</para>
/// </remarks>
sealed class PollEditorPage : ContentPage
{
    const double ListWidth = 270;
    const double FormWidth = 560;

    readonly PollLibrary library;
    readonly AudienceRoom room;
    readonly PresenterShowService shows;
    readonly PollEditorPageLocalized l;

    /// <summary>Text typed and not yet saved, by poll: its question and its six option boxes.</summary>
    readonly Dictionary<string, Draft> drafts = new(StringComparer.Ordinal);
    string? picked;
    /// <summary>The poll waiting for its Delete to be pressed again.</summary>
    string? confirming;
    /// <summary>The box that had the keyboard ("question", "option.2"), given it back when the page is built again.</summary>
    string? typingIn;
    View? askNow;
    int rebuilding;

    public PollEditorPage(PollLibrary library, AudienceRoom room, PresenterShowService shows, PollEditorPageLocalized l)
    {
        this.library = library;
        this.room = room;
        this.shows = shows;
        this.l = l;
        this.Title = l.WindowTitle;
        this.BackgroundColor = Ui.Surface;
        this.Build();
        this.Loaded += (_, _) =>
        {
            this.library.Changed += this.OnLibraryChanged;
            this.room.Changed += this.OnRoomChanged;
        };
        this.Unloaded += (_, _) =>
        {
            this.library.Changed -= this.OnLibraryChanged;
            this.room.Changed -= this.OnRoomChanged;
        };
    }

    /// <summary>Shows this poll, keeping any other's draft for later.</summary>
    public void Pick(string id)
    {
        this.picked = id;
        this.confirming = null;
        this.typingIn = null;
        this.Build();
    }

    void OnLibraryChanged(object? sender, EventArgs e) => this.Soon();

    /// <summary>The audience view going on or off shows or hides Ask now, in place: a vote coming in builds nothing.</summary>
    void OnRoomChanged(object? sender, EventArgs e)
        => this.Dispatcher.Dispatch(() =>
        {
            if (this.askNow != null)
                this.askNow.IsVisible = this.room.IsOpen;
        });

    /// <summary>Once for however many changes come together (a sync bringing several polls).</summary>
    void Soon()
    {
        if (Interlocked.Exchange(ref this.rebuilding, 1) == 1)
            return;
        this.Dispatcher.Dispatch(() =>
        {
            Interlocked.Exchange(ref this.rebuilding, 0);
            this.Build();
        });
    }

    void Build()
    {
        var polls = this.library.Polls;
        if (this.picked == null || polls.All(p => p.Id != this.picked))
            this.picked = polls.FirstOrDefault()?.Id;
        var poll = polls.FirstOrDefault(p => p.Id == this.picked);

        View form = poll == null ? this.Empty() : this.Form(poll, polls);
        this.Content = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(ListWidth), new ColumnDefinition(1), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                this.List(polls).At(column: 0),
                new BoxView { Color = Ui.Separator }.At(column: 1),
                new ScrollView { Content = form, Padding = new Thickness(24, 20) }.At(column: 2)
            }
        };
    }

    // ---------------------------------------------------------------------------------------------
    // The list
    // ---------------------------------------------------------------------------------------------

    View List(IReadOnlyList<SavedPoll> polls)
    {
        var rows = new VerticalStackLayout { Spacing = 4 };
        foreach (var (poll, i) in polls.Select((p, i) => (p, i)))
            rows.Children.Add(this.Row(poll, i));

        var header = new Grid
        {
            Padding = new Thickness(16, 16, 12, 8),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Label(this.l.Polls, 17, bold: true).CenteredVertically().At(column: 0),
                Ui.Chip(this.l.NewPoll, () => this.Pick(this.library.Add()), tint: Ui.Blue, symbol: "plus", id: "PollEditorNew").At(column: 1)
            }
        };
        var about = Ui.Label(polls.Count == 0 ? this.l.NoPolls : this.l.ListFooter, 11, color: Ui.Tertiary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        about.Margin = new Thickness(16, 8, 16, 16);

        return new Grid
        {
            BackgroundColor = Ui.Raised.WithAlpha(0.35f),
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
            Children =
            {
                header.At(row: 0),
                new ScrollView { Content = rows, Padding = new Thickness(8, 0) }.At(row: 1),
                about.At(row: 2)
            }
        };
    }

    /// <summary>A poll in the list: its number and question, and under it how it runs or what it's missing.</summary>
    View Row(SavedPoll poll, int index)
    {
        var selected = poll.Id == this.picked;
        var draft = this.drafts.GetValueOrDefault(poll.Id);
        var question = AudienceRoom.Tidy(draft?.Question ?? poll.Question);
        var title = Ui.Label($"{index + 1}. {(question.Length > 0 ? question : this.l.Untitled)}", 13, bold: true, color: selected ? Ui.Text : Ui.Secondary);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.MaxLines = 1;

        var (line, color) = draft != null
            ? (this.l.Unsaved, Ui.Orange)
            : !poll.IsReady
                ? (this.Problem(poll.Problem), Ui.Orange)
                : (this.Summary(poll), Ui.Tertiary);
        var under = Ui.Label(line, 11, color: color);
        under.LineBreakMode = LineBreakMode.TailTruncation;
        under.MaxLines = 1;

        var id = poll.Id;
        var surface = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = selected ? Ui.Raised : Colors.Transparent,
            Padding = new Thickness(10, 7),
            Content = new VerticalStackLayout { Spacing = 2, Children = { title, under } }
        };
        return surface.Named("presentation.polls.row").Pressable(() => this.Pick(id));
    }

    /// <summary>How a ready poll runs, in a line: "3 options · 1:00 · Quiz · Slide 4 of Keynote.pptx".</summary>
    string Summary(SavedPoll poll)
    {
        var rules = poll.Rules;
        var parts = new List<string> { this.l.OptionsFormat(poll.Choices.Count) };
        if (rules.TimeLimit > 0)
            parts.Add(PollClock.Format(rules.TimeLimit));
        if (poll.RoomRules.IsQuiz)
            parts.Add(this.l.Quiz);
        else if (poll.RoomRules.MostPicks > 1)
            parts.Add(this.l.UpToFormat(poll.RoomRules.MostPicks));
        if (rules.HideResults)
            parts.Add(this.l.Hidden);
        if (poll.Slide is { } slide)
            parts.Add(this.l.SlideFormat(slide.Number));
        return String.Join(" · ", parts);
    }

    string Problem(PollProblem problem) => problem switch
    {
        PollProblem.NoQuestion => this.l.NeedsQuestion,
        PollProblem.TooFewOptions => this.l.NeedsOptions,
        PollProblem.TooLong => this.l.TooLongFormat(AudienceRoom.MaxPollQuestion, AudienceRoom.MaxOption),
        _ => ""
    };

    View Empty()
    {
        var about = Ui.Label(this.l.EmptyAbout, 13, color: Ui.Secondary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        return new VerticalStackLayout
        {
            Spacing = 14,
            WidthRequest = FormWidth,
            HorizontalOptions = LayoutOptions.Start,
            Children =
            {
                Ui.Label(this.l.EmptyTitle, 20, bold: true),
                about,
                NewButton()
            }
        };

        View NewButton()
        {
            var chip = Ui.Chip(this.l.NewPoll, () => this.Pick(this.library.Add()), selected: true, tint: Ui.Blue, symbol: "plus");
            chip.HorizontalOptions = LayoutOptions.Start;
            return chip;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The poll picked
    // ---------------------------------------------------------------------------------------------

    View Form(SavedPoll poll, IReadOnlyList<SavedPoll> polls)
    {
        var id = poll.Id;
        var draft = this.drafts.GetValueOrDefault(id) ?? Draft.Of(poll);
        var form = new VerticalStackLayout { Spacing = 14, WidthRequest = FormWidth, HorizontalOptions = LayoutOptions.Start };

        // The question and the options, with the row to keep or put back what's typed.
        var saveRow = new Grid
        {
            ColumnSpacing = 8,
            IsVisible = this.drafts.ContainsKey(id),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Label(this.l.Unsaved, 12, color: Ui.Orange).CenteredVertically().At(column: 0),
                Ui.Chip(this.l.Revert, () => this.Revert(id)).At(column: 1),
                Ui.Chip(this.l.Save, () => this.Save(id), selected: true, tint: Ui.Blue, symbol: "checkmark", id: "PollEditorSave").At(column: 2)
            }
        };

        void Typed()
        {
            this.drafts[id] = draft;
            saveRow.IsVisible = true;
        }

        var question = this.Box("question", this.l.QuestionPlaceholder, draft.Question, AudienceRoom.MaxPollQuestion, 16, text =>
        {
            draft.Question = text;
            Typed();
        }, () => this.Save(id));
        form.Children.Add(Section(this.l.Question, question));

        var correct = poll.Rules.Correct;
        var options = new VerticalStackLayout { Spacing = 6 };
        for (var i = 0; i < AudienceRoom.MaxOptions; i++)
        {
            var at = i;
            var box = this.Box($"option.{at}", this.l.OptionFormat(at + 1), draft.Options[at], AudienceRoom.MaxOption, 13, text =>
            {
                draft.Options[at] = text;
                Typed();
            }, () => this.Save(id));
            var right = correct == at;
            // The right answer, for a quiz: a tick beside its box, pressed again to make it no quiz at all.
            var tick = Ui.SymbolButton(right ? "checkmark.circle.fill" : "circle", () => this.SetCorrect(poll, right ? null : at), 17,
                right ? Ui.Green : Ui.Tertiary, right ? this.l.NotTheAnswer : this.l.MarkAnswer, padding: new Thickness(4));
            options.Children.Add(new Grid
            {
                ColumnSpacing = 6,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { box.At(column: 0), tick.Named("presentation.polls.answer").CenteredVertically().At(column: 1) }
            });
        }
        form.Children.Add(Section(this.l.Options, options, this.l.OptionsHint));
        form.Children.Add(saveRow);
        if (!poll.IsReady && !this.drafts.ContainsKey(id))
            form.Children.Add(Ui.Label(this.Problem(poll.Problem), 12, color: Ui.Orange));

        form.Children.Add(this.HowItRuns(poll));
        form.Children.Add(this.OnASlide(poll));
        form.Children.Add(this.Preview(poll, draft));
        form.Children.Add(this.Actions(poll, polls));
        return form;
    }

    /// <summary>The time limit, the picks, changing a vote and hidden results, each acting at once.</summary>
    View HowItRuns(SavedPoll poll)
    {
        var id = poll.Id;
        var rules = poll.Rules;
        var room = poll.RoomRules;
        var section = new VerticalStackLayout { Spacing = 10 };

        var limits = PollRules.TimeLimits
            .Select(seconds => Ui.Chip(seconds == 0 ? this.l.NoLimit : PollClock.Format(seconds),
                () => this.library.SetRules(id, rules with { TimeLimit = seconds }),
                selected: rules.TimeLimit == seconds, tint: Ui.Orange, symbol: seconds == 0 ? null : "timer"))
            .ToList();
        section.Children.Add(Field(this.l.TimeLimit, SettingsKit.ChipRows(limits, FormWidth), this.l.TimeLimitHint));

        // Picks: one, or up to as many options as it has. A quiz has one right answer, so one pick.
        View picks;
        if (room.IsQuiz)
        {
            picks = Ui.Label(this.l.QuizOnePick, 12, color: Ui.Tertiary);
        }
        else
        {
            var most = Math.Max(1, poll.Choices.Count);
            var chips = Enumerable.Range(1, most)
                .Select(n => Ui.Chip(n == 1 ? this.l.OnePick : this.l.UpToFormat(n),
                    () => this.library.SetRules(id, rules with { MostPicks = n }),
                    selected: room.MostPicks == n, tint: Ui.Teal))
                .ToList();
            picks = SettingsKit.ChipRows(chips, FormWidth);
        }
        section.Children.Add(Field(this.l.Picks, picks, null));

        section.Children.Add(TabSettings.Card(
        [
            TabSettings.Switch(this.l.ChangeVote, "arrow.triangle.2.circlepath", Ui.Teal, rules.ChangeVote,
                on => this.library.SetRules(id, rules with { ChangeVote = on })),
            TabSettings.Switch(this.l.HideResults, "eye.slash", Ui.Purple, rules.HideResults,
                on => this.library.SetRules(id, rules with { HideResults = on }))
        ]));
        var hint = Ui.Label(room.IsQuiz ? this.l.QuizOn : this.l.QuizOff, 11, color: room.IsQuiz ? Ui.Green : Ui.Tertiary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        section.Children.Add(hint);
        return Section(this.l.HowItRuns, section);
    }

    /// <summary>
    /// The slide it opens on by itself: none, or a deck (the one open, the recent ones, and the one it names if that's
    /// neither) and the slide's number in it.
    /// </summary>
    View OnASlide(SavedPoll poll)
    {
        var id = poll.Id;
        var slide = poll.Slide;
        var decks = new List<(string Name, int Count)>();
        if (this.shows.Loaded is { } open)
            decks.Add((PollSlide.DeckOf(open.Path), open.Count));
        foreach (var path in this.shows.Recents.Where(p => decks.All(d => !String.Equals(d.Name, PollSlide.DeckOf(p), StringComparison.OrdinalIgnoreCase))))
            decks.Add((PollSlide.DeckOf(path), this.shows.KnownCount(path)));
        if (slide != null && decks.All(d => !String.Equals(d.Name, slide.Deck, StringComparison.OrdinalIgnoreCase)))
            decks.Add((slide.Deck, 0));

        var chips = new List<View> { Ui.Chip(this.l.NoSlide, () => this.library.SetSlide(id, null), selected: slide == null) };
        chips.AddRange(decks.Select(d => Ui.Chip(d.Name, () => this.library.SetSlide(id, new PollSlide(d.Name, Math.Max(1, slide?.Number ?? 1))),
            selected: slide != null && String.Equals(slide.Deck, d.Name, StringComparison.OrdinalIgnoreCase), tint: Ui.Yellow, symbol: "play.rectangle.fill")));

        var section = new VerticalStackLayout { Spacing = 10 };
        section.Children.Add(SettingsKit.ChipRows(chips, FormWidth));
        if (slide != null)
        {
            var count = decks.FirstOrDefault(d => String.Equals(d.Name, slide.Deck, StringComparison.OrdinalIgnoreCase)).Count;
            section.Children.Add(TabSettings.Card(
            [
                TabSettings.Stepper(this.l.SlideNumber, "list.number", Ui.Yellow, slide.Number, 1, count > 0 ? count : 999, count > 0 ? this.l.OfFormat(count) : "",
                    n => this.library.SetSlide(id, slide with { Number = (int)n }))
            ]));
        }
        else if (decks.Count == 0)
        {
            section.Children.Add(Ui.Label(this.l.NoDecks, 11, color: Ui.Tertiary));
        }
        return Section(this.l.OpenOnSlide, section, this.l.OpenOnSlideHint);
    }

    /// <summary>What a phone will see, as it's typed: the question, the options to press, and the line under them.</summary>
    View Preview(SavedPoll poll, Draft draft)
    {
        var room = poll.RoomRules;
        var question = AudienceRoom.Tidy(draft.Question);
        var phone = new VerticalStackLayout { Spacing = 8 };
        var top = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(this.l.PollOnPhone, Ui.Yellow).CenteredVertically().At(column: 0) }
        };
        if (poll.Rules.TimeLimit > 0)
            top.Children.Add(Ui.Label(PollClock.Format(poll.Rules.TimeLimit), 14, bold: true, color: Ui.Yellow).At(column: 1));
        phone.Children.Add(top);
        var asked = Ui.Label(question.Length > 0 ? question : this.l.QuestionPlaceholder, 16, bold: true, color: question.Length > 0 ? Ui.Text : Ui.Tertiary);
        asked.LineBreakMode = LineBreakMode.WordWrap;
        phone.Children.Add(asked);
        foreach (var option in draft.Options.Select(AudienceRoom.Tidy).Where(o => o.Length > 0))
        {
            var name = Ui.Label(option, 13, bold: true);
            name.LineBreakMode = LineBreakMode.WordWrap;
            phone.Children.Add(new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                BackgroundColor = Ui.Raised,
                Padding = new Thickness(12, 10),
                Content = name
            });
        }
        var note = new List<string>();
        if (room.MostPicks > 1)
            note.Add(this.l.PhonePicksFormat(room.MostPicks));
        if (poll.Rules.ChangeVote)
            note.Add(this.l.PhoneCanChange);
        if (poll.Rules.HideResults)
            note.Add(this.l.PhoneHidden);
        if (note.Count > 0)
        {
            var line = Ui.Label(String.Join(" ", note), 11, color: Ui.Secondary);
            line.LineBreakMode = LineBreakMode.WordWrap;
            phone.Children.Add(line);
        }

        var frame = new Border
        {
            Stroke = Ui.Separator,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            BackgroundColor = Color.FromArgb("#22110a"),
            Padding = new Thickness(16, 14),
            WidthRequest = 320,
            HorizontalOptions = LayoutOptions.Start,
            Content = phone
        };
        return Section(this.l.Preview, frame);
    }

    /// <summary>Ask now (while the audience view is on), Up, Down, Duplicate and Delete, a second press to confirm.</summary>
    View Actions(SavedPoll poll, IReadOnlyList<SavedPoll> polls)
    {
        var id = poll.Id;
        var at = polls.ToList().FindIndex(p => p.Id == id);
        var chips = new List<View>();

        this.askNow = Ui.Chip(this.l.AskNow, () =>
        {
            this.Save(id);
            this.library.Use(id, open: true);
            Usage.Action("presentation.poll.ask", ("from", "editor"));
        }, selected: true, tint: Ui.Green, symbol: "play.fill", id: "PollEditorAsk");
        this.askNow.IsVisible = this.room.IsOpen && poll.IsReady;
        chips.Add(this.askNow);
        if (at > 0)
            chips.Add(Ui.Chip(this.l.MoveUp, () => this.library.Move(id, -1), symbol: "chevron.up"));
        if (at < polls.Count - 1)
            chips.Add(Ui.Chip(this.l.MoveDown, () => this.library.Move(id, 1), symbol: "chevron.down"));
        chips.Add(Ui.Chip(this.l.Duplicate, () =>
        {
            this.Save(id);
            if (this.library.Duplicate(id) is { } copy)
                this.Pick(copy);
        }, symbol: "doc.on.doc"));
        if (this.confirming == id)
        {
            chips.Add(Ui.Chip(this.l.DeleteConfirm, () =>
            {
                this.confirming = null;
                this.drafts.Remove(id);
                this.library.Delete(id);
            }, selected: true, tint: Ui.Red, symbol: "trash"));
            chips.Add(Ui.Chip(this.l.Keep, () =>
            {
                this.confirming = null;
                this.Build();
            }));
        }
        else
        {
            chips.Add(Ui.Chip(this.l.Delete, () =>
            {
                this.confirming = id;
                this.Build();
            }, symbol: "trash"));
        }
        return new VerticalStackLayout { Spacing = 8, Padding = new Thickness(0, 4, 0, 12), Children = { new BoxView { Color = Ui.Separator, HeightRequest = 1 }, SettingsKit.ChipRows(chips, FormWidth) } };
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>The draft kept, the poll's text as typed.</summary>
    void Save(string id)
    {
        if (!this.drafts.Remove(id, out var draft))
            return;
        this.library.SetText(id, draft.Question, draft.Options);
        // The library's change builds the page again; with nothing changed (the same text), build it here.
        this.Soon();
    }

    void Revert(string id)
    {
        this.drafts.Remove(id);
        this.typingIn = null;
        this.Build();
    }

    /// <summary>The right answer, or none: by its box's place, as the poll keeps its options.</summary>
    void SetCorrect(SavedPoll poll, int? at)
    {
        // What's typed and not saved is kept first, so the tick lands on the option as it reads.
        this.Save(poll.Id);
        this.library.SetRules(poll.Id, poll.Rules with { Correct = at });
    }

    /// <summary>A text box: Return saves, and it says when it has the keyboard so a rebuild can give it back.</summary>
    Entry Box(string key, string placeholder, string text, int length, double size, Action<string> typed, Action returned)
    {
        var box = new Entry
        {
            Text = text,
            Placeholder = placeholder,
            MaxLength = length,
            FontSize = size,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Ui.Raised,
            AutomationId = $"PollEditor.{key}"
        };
        box.TextChanged += (_, e) => typed(e.NewTextValue ?? "");
        box.Completed += (_, _) => returned();
        box.Focused += (_, _) => this.typingIn = key;
        box.Unfocused += (_, _) =>
        {
            if (this.typingIn == key)
                this.typingIn = null;
        };
        if (this.typingIn == key)
            box.Loaded += (_, _) => box.Dispatcher.Dispatch(() => box.Focus());
        return box;
    }

    static View Section(string title, View content, string? footer = null)
    {
        var section = new VerticalStackLayout { Spacing = 8, Children = { Ui.Caption(title), content } };
        if (footer != null)
        {
            var hint = Ui.Label(footer, 11, color: Ui.Tertiary);
            hint.LineBreakMode = LineBreakMode.WordWrap;
            section.Children.Add(hint);
        }
        return section;
    }

    static View Field(string title, View content, string? footer)
    {
        var field = new VerticalStackLayout { Spacing = 6, Children = { Ui.Label(title, 13, bold: true), content } };
        if (footer != null)
        {
            var hint = Ui.Label(footer, 11, color: Ui.Tertiary);
            hint.LineBreakMode = LineBreakMode.WordWrap;
            field.Children.Add(hint);
        }
        return field;
    }

    /// <summary>A poll's text as it's being typed: its question and all six option boxes.</summary>
    sealed class Draft
    {
        public string Question { get; set; } = "";

        public string[] Options { get; } = new string[AudienceRoom.MaxOptions];

        public static Draft Of(SavedPoll poll)
        {
            var draft = new Draft { Question = poll.Question };
            for (var i = 0; i < AudienceRoom.MaxOptions; i++)
                draft.Options[i] = i < poll.Options.Count ? poll.Options[i] : "";
            return draft;
        }
    }
}
