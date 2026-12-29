using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The presenter's own window, on the laptop while the slides are on the projector (or beside the slides in a window):
/// slide x of y and a typed slide number, the timer (pause and reset) and the clock; the current slide live, the next and
/// previous slides; the notes large, with A− and A+; Back, Next, Black, White and End; and a strip of every slide to jump
/// to. PowerPoint's Presenter View laid out for a laptop screen. The show's keys work here (see <see cref="ShowKeys"/>).
/// While the audience view is on, the audience's questions share the notes' place (each to put on screen, mark answered
/// or dismiss), and the controls put the code to join or the poll's results over the slides, and make a new poll.
/// </summary>
sealed class PresenterPage : ContentPage
{
    const double MinNotesSize = 14;
    const double MaxNotesSize = 44;
    const double StripHeight = 72;

    readonly SlideShowSession session;
    readonly SlideThumbnails thumbnails;
    readonly PresenterPageLocalized l;
    readonly Label progress = Ui.Label("", 17, bold: true);
    readonly Label typed = Ui.Label("", 17, bold: true, color: Ui.Yellow);
    readonly Label timer = Ui.Label("", 22, bold: true);
    readonly Label clock = Ui.Label("", 17, color: Ui.Secondary);
    readonly Label nextTitle = Ui.Label("", 13, color: Ui.Secondary);
    readonly Image next = new() { Aspect = Aspect.AspectFit, HeightRequest = 200 };
    readonly Image previous = new() { Aspect = Aspect.AspectFit, HeightRequest = 90 };
    readonly Label notes = Ui.Label("", 24);
    readonly ScrollView notesScroll = new();
    readonly HorizontalStackLayout strip = new() { Spacing = 8, Padding = new Thickness(4) };
    readonly List<(int Slide, Border Frame)> stripItems = [];
    readonly AudienceRoom? audience;
    readonly Action? newPoll;
    readonly HorizontalStackLayout audienceControls = new() { Spacing = 10, IsVisible = false };
    /// <summary>Thirty seconds more for the poll: there only while an open poll has a time limit.</summary>
    View? addTime;
    readonly VerticalStackLayout questionList = new() { Spacing = 10 };
    readonly ScrollView questionScroll = new() { IsVisible = false };
    readonly Label questionCount = Ui.Label("", 12, bold: true, color: Ui.Yellow);
    View? questionsToggle;
    View? pauseButton;
    View? resumeButton;
    IDispatcherTimer? ticker;
    int shownSlide = -1;
    int audienceRefreshing;

    /// <param name="audience">The audience view's room, for its questions and poll; null where there's none.</param>
    /// <param name="newPoll">Opens the form for a new poll.</param>
    public PresenterPage(SlideShowSession session, SlideThumbnails thumbnails, PresenterPageLocalized l, AudienceRoom? audience = null, Action? newPoll = null)
    {
        this.session = session;
        this.thumbnails = thumbnails;
        this.l = l;
        this.audience = audience;
        this.newPoll = newPoll;
        this.BackgroundColor = Colors.Black;
        this.Padding = new Thickness(20, 16);
        this.SafeAreaEdges = SafeAreaEdges.None;

        this.notes.LineBreakMode = LineBreakMode.WordWrap;
        this.notesScroll.Content = this.notes;
        this.nextTitle.MaxLines = 2;
        this.nextTitle.LineBreakMode = LineBreakMode.TailTruncation;

        var grid = new Grid
        {
            RowSpacing = 14,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(new GridLength(StripHeight + 16))]
        };
        grid.Children.Add(this.TopBar().At(row: 0));
        grid.Children.Add(this.Middle().At(row: 1));
        grid.Children.Add(this.Controls().At(row: 2));
        grid.Children.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = this.strip }.At(row: 3));
        this.Content = grid;
        this.BuildStrip();

        this.questionScroll.Content = this.questionList;

        this.session.Changed += this.OnChanged;
        this.Loaded += (_, _) =>
        {
            this.Refresh();
            this.StartTicking();
            if (this.audience != null)
            {
                this.audience.Changed += this.OnAudienceChanged;
                this.RefreshAudience();
            }
        };
        this.Unloaded += (_, _) =>
        {
            this.session.Changed -= this.OnChanged;
            if (this.audience != null)
                this.audience.Changed -= this.OnAudienceChanged;
            this.ticker?.Stop();
            this.ticker = null;
        };
    }

    View TopBar()
    {
        this.pauseButton = Ui.Chip(this.l.Pause, () => this.session.PauseTimer(true), symbol: "pause.fill");
        this.resumeButton = Ui.Chip(this.l.Resume, () => this.session.PauseTimer(false), tint: Ui.Orange, selected: true, symbol: "play.fill");
        this.resumeButton.IsVisible = false;
        var reset = Ui.Chip(this.l.Reset, this.session.ResetTimer, symbol: "arrow.counterclockwise");
        var bar = new Grid
        {
            ColumnSpacing = 14,
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)
            ]
        };
        bar.Children.Add(this.progress.CenteredVertically().At(column: 0));
        bar.Children.Add(this.typed.CenteredVertically().At(column: 1));
        bar.Children.Add(this.timer.CenteredVertically().At(column: 3));
        bar.Children.Add(this.pauseButton.CenteredVertically().At(column: 4));
        bar.Children.Add(this.resumeButton.CenteredVertically().At(column: 4));
        bar.Children.Add(reset.CenteredVertically().At(column: 5));
        bar.Children.Add(this.clock.CenteredVertically().At(column: 6));
        return bar;
    }

    View Middle()
    {
        // The slide on screen, live: the same controller the audience window draws.
        var live = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Black,
            Content = new ShowSurface(this.session.Controller, () => this.session.Next(fromClick: true))
        };

        var smaller = Ui.SymbolButton("textformat.size.smaller", () => this.Resize(-2), 15, Ui.Secondary, this.l.Smaller);
        var larger = Ui.SymbolButton("textformat.size.larger", () => this.Resize(2), 15, Ui.Secondary, this.l.Larger);
        // The audience's questions, while the audience view is on, in the notes' place at a press.
        this.questionsToggle = Ui.Chip(this.l.Questions, this.ToggleQuestions, symbol: "questionmark.bubble");
        this.questionsToggle.IsVisible = false;
        this.questionCount.IsVisible = false;
        var notesHeader = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 6,
            Children =
            {
                Ui.Label(this.l.Notes, 12, bold: true, color: Ui.Secondary).CenteredVertically().At(column: 0),
                this.questionCount.CenteredVertically().At(column: 1),
                this.questionsToggle.CenteredVertically().At(column: 2),
                smaller.At(column: 3),
                larger.At(column: 4)
            }
        };

        var side = new Grid
        {
            RowSpacing = 8,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        side.Children.Add(Ui.Label(this.l.NextSlide, 12, bold: true, color: Ui.Secondary).At(row: 0));
        side.Children.Add(this.next.At(row: 1));
        side.Children.Add(this.nextTitle.At(row: 2));
        side.Children.Add(new HorizontalStackLayout
        {
            Spacing = 10,
            Children = { Ui.Label(this.l.PreviousSlide, 12, bold: true, color: Ui.Secondary).CenteredVertically(), this.previous }
        }.At(row: 3));
        side.Children.Add(notesHeader.At(row: 4));
        side.Children.Add(this.notesScroll.At(row: 5));
        side.Children.Add(this.questionScroll.At(row: 5));

        return new Grid
        {
            ColumnSpacing = 18,
            ColumnDefinitions = [new ColumnDefinition(new GridLength(3, GridUnitType.Star)), new ColumnDefinition(new GridLength(2, GridUnitType.Star))],
            Children = { live.At(column: 0), side.At(column: 1) }
        };
    }

    View Controls()
    {
        if (this.audience is { } room)
        {
            // Built once, shown while the audience view is on.
            this.audienceControls.Children.Add(Ui.Chip(this.l.Code, room.ToggleCode, tint: Ui.Yellow, symbol: "qrcode"));
            this.audienceControls.Children.Add(Ui.Chip(this.l.PollResults, room.TogglePollOnScreen, tint: Ui.Yellow, symbol: "chart.bar.fill"));
            this.addTime = Ui.Chip(this.l.AddTime, () => room.AddTime(TimeSpan.FromSeconds(30)), symbol: "plus.circle.fill");
            this.addTime.IsVisible = false;
            this.audienceControls.Children.Add(this.addTime);
            if (this.newPoll is { } poll)
                this.audienceControls.Children.Add(Ui.Chip(this.l.NewPoll, poll, symbol: "plus"));
            // The poll's time left, while it has some.
            this.audienceControls.Children.Add(new PollCountdown(room, 16));
        }
        return new HorizontalStackLayout
        {
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Chip(this.l.Back, this.session.Previous, symbol: "chevron.left"),
                Ui.Chip(this.l.Next, () => this.session.Next(), tint: Ui.Blue, selected: true, symbol: "chevron.right"),
                Ui.Chip(this.l.Black, () => this.session.ToggleScreen(ShowScreen.Black), symbol: "rectangle.fill"),
                Ui.Chip(this.l.White, () => this.session.ToggleScreen(ShowScreen.White), symbol: "rectangle"),
                Ui.Chip(this.l.End, this.session.End, tint: Ui.Red, symbol: "xmark"),
                this.audienceControls
            }
        };
    }

    // ---------------------------------------------------------------------------------------------
    // The audience view
    // ---------------------------------------------------------------------------------------------

    /// <summary>The questions in the notes' place, or the notes again.</summary>
    void ToggleQuestions()
    {
        var showing = !this.questionScroll.IsVisible;
        this.questionScroll.IsVisible = showing;
        this.notesScroll.IsVisible = !showing;
    }

    /// <summary>Catches up once for however many changes came while it waited (a room voting at once).</summary>
    void OnAudienceChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref this.audienceRefreshing, 1) == 1)
            return;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), () =>
        {
            Interlocked.Exchange(ref this.audienceRefreshing, 0);
            this.RefreshAudience();
        });
    }

    /// <summary>
    /// The audience controls shown while the audience view is on, and its questions listed as the tab lists them (see
    /// <see cref="AudienceRoom.Ranked"/>): waiting before answered, the most upvoted first, then the newest.
    /// </summary>
    void RefreshAudience()
    {
        if (this.audience is not { } room)
            return;
        var open = room.IsOpen;
        this.audienceControls.IsVisible = open;
        if (this.addTime != null)
            this.addTime.IsVisible = room.Poll is { State: PollState.Open, ClosesAt: not null };
        if (this.questionsToggle != null)
            this.questionsToggle.IsVisible = open;
        var fresh = room.NewQuestions;
        this.questionCount.IsVisible = open && fresh > 0;
        this.questionCount.Text = this.l.NewQuestionsFormat(fresh);
        if (!open && this.questionScroll.IsVisible)
            this.ToggleQuestions();

        var shown = room.ShownQuestion?.Id;
        var questions = room.Ranked;
        this.questionList.Children.Clear();
        if (questions.Count == 0)
            this.questionList.Children.Add(Ui.Label(this.l.NoQuestions, 15, color: Ui.Tertiary));
        foreach (var question in questions)
            this.questionList.Children.Add(this.QuestionRow(room, question, question.Id == shown));
    }

    View QuestionRow(AudienceRoom room, AudienceQuestion question, bool onScreen)
    {
        var answered = question.State == QuestionState.Answered;
        var text = Ui.Label(question.Text, 18, color: answered ? Ui.Tertiary : Ui.Text);
        text.LineBreakMode = LineBreakMode.WordWrap;
        text.MaxLines = 8;
        var votes = question.Votes switch
        {
            0 => "",
            1 => this.l.OneUpvote + " · ",
            var n => this.l.UpvotesFormat(n) + " · "
        };
        var who = Ui.Label(votes + (question.Name ?? this.l.Anonymous), 12, color: question.Votes > 0 ? Ui.Secondary : Ui.Tertiary);
        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                onScreen
                    ? Ui.Chip(this.l.OffScreen, room.Hide, selected: true, tint: Ui.Yellow, symbol: "eye.slash")
                    : Ui.Chip(this.l.OnScreen, () => room.ShowQuestion(question.Id), symbol: "play.rectangle.fill"),
                Ui.Chip(this.l.Answered, () => room.Answer(question.Id), selected: answered, tint: Ui.Green, symbol: "checkmark"),
                Ui.Chip(this.l.Dismiss, () => room.Dismiss(question.Id), symbol: "xmark")
            }
        };
        return new VerticalStackLayout { Spacing = 4, Children = { text, who, buttons } };
    }

    /// <summary>A small picture of every slide the show plays, filled in as each is rendered.</summary>
    void BuildStrip()
    {
        foreach (var slide in this.session.Controller.Order)
        {
            var image = new Image { Aspect = Aspect.AspectFit, HeightRequest = StripHeight, WidthRequest = StripHeight * 16 / 9 };
            var frame = new Border
            {
                StrokeThickness = 2,
                Stroke = Colors.Transparent,
                BackgroundColor = Ui.Raised,
                Padding = 0,
                Content = image
            };
            var target = slide;
            frame.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
            {
                Breadcrumbs.Tapped("presentation.slide");
                this.session.GoTo(target);
            }) });
            this.strip.Children.Add(frame);
            this.stripItems.Add((slide, frame));
            _ = this.LoadAsync(image, slide, SlideThumbnails.Widths[0]);
        }
    }

    async Task LoadAsync(Image image, int slide, int width)
    {
        var bytes = await this.thumbnails.GetAsync(slide, width);
        image.Source = bytes == null ? null : ImageSource.FromStream(() => new MemoryStream(bytes));
    }

    void OnChanged(object? sender, EventArgs e) => this.Refresh();

    /// <summary>Everything but the clock, after the show moved.</summary>
    void Refresh()
    {
        var state = this.session.State();
        this.progress.Text = state.AtEnd ? this.l.EndOfShow : this.l.SlideOfFormat(state.Position, state.Count);
        this.typed.Text = this.session.Typed.Length > 0 ? this.l.GoToFormat(this.session.Typed) : "";
        // Pause and Resume share a place: whichever the timer can do now.
        if (this.pauseButton != null && this.resumeButton != null)
        {
            this.pauseButton.IsVisible = !state.TimerPaused;
            this.resumeButton.IsVisible = state.TimerPaused;
        }
        this.UpdateTimer();

        if (state.Slide == this.shownSlide)
            return;
        // A new slide: the pictures beside it, its notes from the top, and its place in the strip.
        this.shownSlide = state.Slide;
        this.notes.Text = String.IsNullOrWhiteSpace(state.Notes) ? this.l.NoNotes : state.Notes;
        this.notes.TextColor = String.IsNullOrWhiteSpace(state.Notes) ? Ui.Tertiary : Ui.Text;
        _ = this.notesScroll.ScrollToAsync(0, 0, false);
        this.nextTitle.Text = state.Next == null ? this.l.LastSlide : state.NextTitle ?? "";
        this.next.Source = null;
        this.previous.Source = null;
        if (state.Next is { } n)
            _ = this.LoadAsync(this.next, n, SlideThumbnails.Widths[2]);
        if (state.Previous is { } p)
            _ = this.LoadAsync(this.previous, p, SlideThumbnails.Widths[0]);
        foreach (var (slide, frame) in this.stripItems)
            frame.Stroke = slide == state.Slide ? Ui.Blue : Colors.Transparent;
    }

    void Resize(double by) => this.notes.FontSize = Math.Clamp(this.notes.FontSize + by, MinNotesSize, MaxNotesSize);

    /// <summary>The timer and the clock, once a second: nothing else moves on its own.</summary>
    void StartTicking()
    {
        if (this.ticker != null)
            return;
        this.ticker = this.Dispatcher.CreateTimer();
        this.ticker.Interval = TimeSpan.FromSeconds(1);
        this.ticker.Tick += (_, _) => this.UpdateTimer();
        this.ticker.Start();
    }

    void UpdateTimer()
    {
        var elapsed = this.session.Elapsed;
        this.timer.Text = elapsed.TotalHours >= 1 ? elapsed.ToString(@"h\:mm\:ss") : elapsed.ToString(@"mm\:ss");
        this.timer.TextColor = this.session.Controller.IsPaused ? Ui.Orange : Ui.Text;
        this.clock.Text = DateTime.Now.ToShortTimeString();
    }
}
