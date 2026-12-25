using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The poll editor, in place of the Presentation tab's cards while it's open (see <see cref="PollEditor"/>): a way back to
/// them and New poll along the top, the polls as chips in the order they're asked, and under them the one picked: its
/// question and options, how it runs (a time limit, how many options a phone may pick, changing a vote, results hidden
/// until it closes, a right answer), the slide it opens on, what the phones will see, and Ask now, Up, Down, Duplicate and
/// Delete. On a head whose panel can't be typed in, the same view fills the poll editor's window.
/// </summary>
/// <remarks>
/// What's typed is kept only by Save (or Return in a box), as Settings keeps it; until then it's a draft, kept in the
/// editor per poll as the tab is built again, so another poll can be looked at meanwhile. Everything else (chips,
/// switches, buttons) acts at once. Built whole each time: nothing in it changes in place but the Unsaved row.
/// </remarks>
sealed class PollsScreen : VerticalStackLayout
{
    readonly PollEditor editor;
    readonly PollLibrary library;
    readonly AudienceRoom room;
    readonly PresenterShowService shows;
    readonly PollsScreenLocalized l;
    readonly double width;

    /// <param name="inWindow">In the poll editor's window: no way back to the tab's cards, which the window's close is.</param>
    public PollsScreen(PollEditor editor, PollLibrary library, AudienceRoom room, PresenterShowService shows, PollsScreenLocalized l, double width, bool inWindow)
    {
        this.editor = editor;
        this.library = library;
        this.room = room;
        this.shows = shows;
        this.l = l;
        this.width = width;
        this.Spacing = 14;
        this.WidthRequest = width;
        this.HorizontalOptions = LayoutOptions.Start;

        var polls = library.Polls;
        var picked = polls.FirstOrDefault(p => p.Id == editor.Picked) ?? polls.FirstOrDefault();

        this.Children.Add(this.Header(inWindow));
        if (picked == null)
        {
            this.Children.Add(this.Empty());
            return;
        }
        this.Children.Add(this.List(polls, picked.Id));
        this.Form(picked, polls);
    }

    // ---------------------------------------------------------------------------------------------
    // Along the top
    // ---------------------------------------------------------------------------------------------

    View Header(bool inWindow)
    {
        var header = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
        };
        if (!inWindow)
            header.Children.Add(Ui.Chip(this.l.Back, this.editor.Close, symbol: "chevron.left", id: "PollEditorBack").At(column: 0));
        header.Children.Add(Ui.Label(this.l.Polls, 17, bold: true).CenteredVertically().At(column: 1));
        header.Children.Add(Ui.Chip(this.l.NewPoll, this.editor.New, tint: Ui.Blue, symbol: "plus", id: "PollEditorNew").At(column: 2));
        return header;
    }

    /// <summary>The polls as chips, numbered in the order they're asked; one waiting to be saved or not ready yet in orange.</summary>
    View List(IReadOnlyList<SavedPoll> polls, string picked)
    {
        var chips = polls.Select((poll, i) =>
        {
            var question = AudienceRoom.Tidy(this.editor.Draft(poll.Id)?.Question ?? poll.Question);
            var short_ = question.Length == 0 ? this.l.Untitled : question.Length > 28 ? question[..27].TrimEnd() + "…" : question;
            var waiting = this.editor.Draft(poll.Id) != null || !poll.IsReady;
            var id = poll.Id;
            return (View)Ui.Chip($"{i + 1}. {short_}", () => this.editor.Pick(id), selected: id == picked, tint: waiting ? Ui.Orange : Ui.Blue)
                .Named("presentation.polls.row");
        }).ToList();

        var footer = Ui.Label(this.l.ListFooter, 11, color: Ui.Tertiary);
        footer.LineBreakMode = LineBreakMode.WordWrap;
        footer.MaxLines = -1;
        return new VerticalStackLayout { Spacing = 6, Children = { SettingsKit.ChipRows(chips, this.width), footer } };
    }

    View Empty()
    {
        var about = Ui.Label(this.l.EmptyAbout, 13, color: Ui.Secondary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        about.MaxLines = -1;
        var chip = Ui.Chip(this.l.NewPoll, this.editor.New, selected: true, tint: Ui.Blue, symbol: "plus");
        chip.HorizontalOptions = LayoutOptions.Start;
        return new VerticalStackLayout { Spacing = 12, Padding = new Thickness(0, 8), Children = { Ui.Label(this.l.EmptyTitle, 17, bold: true), about, chip } };
    }

    // ---------------------------------------------------------------------------------------------
    // The poll picked
    // ---------------------------------------------------------------------------------------------

    void Form(SavedPoll poll, IReadOnlyList<SavedPoll> polls)
    {
        var id = poll.Id;
        var draft = this.editor.Draft(id) ?? PollDraft.Of(poll);

        // The row to keep or put back what's typed, shown as soon as something is.
        var unsaved = Ui.Label(this.l.Unsaved, 12, color: Ui.Orange);
        var saveRow = new Grid
        {
            ColumnSpacing = 8,
            IsVisible = this.editor.Draft(id) != null,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                unsaved.CenteredVertically().At(column: 0),
                Ui.Chip(this.l.Revert, () => this.editor.Revert(id)).At(column: 1),
                Ui.Chip(this.l.Save, () => this.editor.Save(id), selected: true, tint: Ui.Blue, symbol: "checkmark", id: "PollEditorSave").At(column: 2)
            }
        };
        var problem = Ui.Label(poll.IsReady ? "" : this.Problem(poll.Problem), 12, color: Ui.Orange);
        problem.IsVisible = !poll.IsReady && this.editor.Draft(id) == null;

        void Typed(Action<PollDraft> change)
        {
            change(this.editor.Typed(poll));
            saveRow.IsVisible = true;
            // What was wrong with the poll as it's kept isn't what's being typed.
            problem.IsVisible = false;
        }

        var question = new PollBox(this.editor, PollEditor.QuestionKey(id), this.l.QuestionPlaceholder, draft.Question, AudienceRoom.MaxPollQuestion, 15,
            text => Typed(d => d.Question = text),
            () =>
            {
                // Return in the question goes on to the first option, as a new poll is written top to bottom.
                this.editor.HandOver(PollEditor.OptionKey(id, 0));
                this.Saved(id);
            });
        this.Children.Add(Section(this.l.Question, question));

        var correct = poll.Rules.Correct;
        var options = new VerticalStackLayout { Spacing = 6 };
        for (var i = 0; i < AudienceRoom.MaxOptions; i++)
        {
            var at = i;
            var box = new PollBox(this.editor, PollEditor.OptionKey(id, at), this.l.OptionFormat(at + 1), draft.Options[at], AudienceRoom.MaxOption, 13,
                text => Typed(d => d.Options[at] = text),
                () =>
                {
                    if (at + 1 < AudienceRoom.MaxOptions)
                        this.editor.HandOver(PollEditor.OptionKey(id, at + 1));
                    this.Saved(id);
                });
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
        this.Children.Add(Section(this.l.Options, options, this.l.OptionsHint));
        this.Children.Add(saveRow);
        this.Children.Add(problem);

        this.Children.Add(this.HowItRuns(poll));
        this.Children.Add(this.OnASlide(poll));
        this.Children.Add(this.Preview(poll, draft));
        this.Children.Add(this.Actions(poll, polls));
    }

    /// <summary>Return in a box: the draft kept. With nothing to keep (the same text), the box handed the keyboard takes it here.</summary>
    void Saved(string id)
    {
        if (this.editor.Draft(id) == null)
        {
            this.editor.Show();
            return;
        }
        this.editor.Save(id);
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
        section.Children.Add(Field(this.l.TimeLimit, SettingsKit.ChipRows(limits, this.width), this.l.TimeLimitHint));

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
            picks = SettingsKit.ChipRows(chips, this.width);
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
        hint.MaxLines = -1;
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
        section.Children.Add(SettingsKit.ChipRows(chips, this.width));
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

    /// <summary>What a phone will see, as it was last saved or typed: the question, the options to press, and the line under them.</summary>
    View Preview(SavedPoll poll, PollDraft draft)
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
        asked.MaxLines = -1;
        phone.Children.Add(asked);
        foreach (var option in draft.Options.Select(AudienceRoom.Tidy).Where(o => o.Length > 0))
        {
            var name = Ui.Label(option, 13, bold: true);
            name.LineBreakMode = LineBreakMode.WordWrap;
            name.MaxLines = -1;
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
            line.MaxLines = -1;
            phone.Children.Add(line);
        }

        var frame = new Border
        {
            Stroke = Ui.Separator,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            BackgroundColor = Color.FromArgb("#22110a"),
            Padding = new Thickness(16, 14),
            WidthRequest = Math.Min(320, this.width),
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

        if (this.room.IsOpen && poll.IsReady)
        {
            chips.Add(Ui.Chip(this.l.AskNow, () =>
            {
                this.editor.Save(id);
                this.library.Use(id, open: true);
                Usage.Action("presentation.poll.ask", ("from", "editor"));
            }, selected: true, tint: Ui.Green, symbol: "play.fill", id: "PollEditorAsk"));
        }
        if (at > 0)
            chips.Add(Ui.Chip(this.l.MoveUp, () => this.library.Move(id, -1), symbol: "chevron.up"));
        if (at < polls.Count - 1)
            chips.Add(Ui.Chip(this.l.MoveDown, () => this.library.Move(id, 1), symbol: "chevron.down"));
        chips.Add(Ui.Chip(this.l.Duplicate, () =>
        {
            this.editor.Save(id);
            var copy = this.library.Duplicate(id);
            if (copy != null)
                this.editor.Pick(copy);
        }, symbol: "doc.on.doc"));
        if (this.editor.Confirming == id)
        {
            chips.Add(Ui.Chip(this.l.DeleteConfirm, () => this.editor.Delete(id), selected: true, tint: Ui.Red, symbol: "trash"));
            chips.Add(Ui.Chip(this.l.Keep, () => this.editor.AskToDelete(null)));
        }
        else
        {
            chips.Add(Ui.Chip(this.l.Delete, () => this.editor.AskToDelete(id), symbol: "trash"));
        }
        return new VerticalStackLayout { Spacing = 8, Padding = new Thickness(0, 4, 0, 4), Children = { new BoxView { Color = Ui.Separator, HeightRequest = 1 }, SettingsKit.ChipRows(chips, this.width) } };
    }

    // ---------------------------------------------------------------------------------------------

    string Problem(PollProblem problem) => problem switch
    {
        PollProblem.NoQuestion => this.l.NeedsQuestion,
        PollProblem.TooFewOptions => this.l.NeedsOptions,
        PollProblem.TooLong => this.l.TooLongFormat(AudienceRoom.MaxPollQuestion, AudienceRoom.MaxOption),
        _ => ""
    };

    /// <summary>The right answer, or none: by its box's place, as the poll keeps its options.</summary>
    void SetCorrect(SavedPoll poll, int? at)
    {
        // What's typed and not saved is kept first, so the tick lands on the option as it reads.
        this.editor.Save(poll.Id);
        this.library.SetRules(poll.Id, poll.Rules with { Correct = at });
    }

    static View Section(string title, View content, string? footer = null)
    {
        var section = new VerticalStackLayout { Spacing = 8, Children = { Ui.Caption(title), content } };
        if (footer != null)
        {
            var hint = Ui.Label(footer, 11, color: Ui.Tertiary);
            hint.LineBreakMode = LineBreakMode.WordWrap;
            hint.MaxLines = -1;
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
            hint.MaxLines = -1;
            field.Children.Add(hint);
        }
        return field;
    }
}

/// <summary>
/// A text box in the poll editor. In the panel it may take the keyboard only while the pointer is on it or it's typed in,
/// as the panel's search and the Tasks tab's boxes do, so a click on anything else never takes the keyboard from the app in
/// front; and the tab is built again on every change, this box with it, so which box has the keyboard is kept in the
/// editor and a box handed it (the next option after Return) takes it in the tab built next. Return keeps what's typed.
/// </summary>
sealed class PollBox : Border
{
    /// <summary>Long enough for the tab built again to put its own box in, which takes the typing over.</summary>
    static readonly TimeSpan LetGoAfter = TimeSpan.FromMilliseconds(200);

    readonly PollEditor editor;
    readonly string key;
    readonly Entry entry;
    bool pointerOn;
    bool mayType;

    public PollBox(PollEditor editor, string key, string placeholder, string text, int length, double size, Action<string> typed, Action returned)
    {
        this.editor = editor;
        this.key = key;
        // The text field draws itself, as the panel's search does: a surface round it showed as a box in a box.
        this.StrokeThickness = 0;
        this.BackgroundColor = Colors.Transparent;
        this.Padding = 0;

        this.entry = new Entry
        {
            Text = text,
            Placeholder = placeholder,
            MaxLength = length,
            FontSize = size,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent,
            ReturnType = ReturnType.Done,
            AutomationId = "PollEditor." + key.Split(':')[0] + (key.StartsWith("option:", StringComparison.Ordinal) ? "." + key[(key.LastIndexOf(':') + 1)..] : "")
        };
        this.entry.TextChanged += (_, e) => typed(e.NewTextValue ?? "");
        this.entry.Completed += (_, _) => returned();
        this.entry.Focused += (_, _) =>
        {
            this.Let(true);
            editor.StartTyping(this, () => this.HasKeyboard);
        };
        this.entry.Unfocused += (_, _) =>
        {
            this.Let(this.pointerOn);
            this.Dispatcher.DispatchDelayed(LetGoAfter, () =>
            {
                if (!this.entry.IsFocused)
                    editor.StopTyping(this);
            });
        };
        this.entry.Loaded += (_, _) => this.TakeOver();
        this.entry.Unloaded += (_, _) =>
        {
            this.Let(false);
            editor.StopTyping(this);
        };
        this.Content = this.entry;
        Ui.Platform.TrackHover(this, over =>
        {
            this.pointerOn = over;
            this.Let(over || this.entry.IsFocused);
        });
    }

    /// <summary>Focused and allowed the keyboard: typed in now.</summary>
    bool HasKeyboard => this.mayType && this.entry.IsFocused && this.entry.Window != null;

    /// <summary>The box handed the keyboard just now (the next option after Return, a new poll's question) takes it.</summary>
    void TakeOver()
    {
        if (!this.editor.TakesOver(this.key))
            return;
        this.Let(true);
        Ui.Platform.TakeKeyboard(this.entry);
    }

    void Let(bool may)
    {
        if (may == this.mayType)
            return;
        this.mayType = may;
        Ui.Platform.AllowTyping(this.entry, may, this.entry.Unfocus);
    }
}
