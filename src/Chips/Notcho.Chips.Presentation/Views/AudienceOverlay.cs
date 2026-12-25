using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Shiny.Maui.Controls.Barcodes;

namespace Notcho.Views;

/// <summary>
/// What the audience view puts over the slides in the audience window: the code to scan with the address under it in
/// large type, one question for the room to read, or the poll's results. Everything is built once and shown or hidden,
/// sized to the window, and a click anywhere (or Esc, see <see cref="AudienceRoom.DismissOnKey"/>) takes it away.
/// </summary>
/// <remarks>Main thread. The room changes on any thread; the overlay catches up on its own dispatcher.</remarks>
sealed class AudienceOverlay : Grid
{
    static readonly AudienceOverlayLocalized L = new(Strings.For<AudienceOverlay>());

    /// <summary>The plate of the audience page, so the code reads as Notcho's.</summary>
    static readonly Color Plate = Color.FromArgb("#140a05");

    static readonly Color PlateWash = Color.FromRgba(20, 10, 5, 235);

    static readonly Color Cheese = Color.FromArgb("#ffc93c");

    static readonly Color Teal = Color.FromArgb("#2ec4b6");

    /// <summary>The audience page's guacamole: a quiz's right answer.</summary>
    static readonly Color Guac = Color.FromArgb("#8ac926");

    static readonly Color Salsa = Color.FromArgb("#ff5a4e");

    readonly AudienceRoom room;
    readonly VerticalStackLayout codePanel = new() { Spacing = 18, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    readonly QRCodeView code = new() { BackgroundColor = Colors.White };
    readonly Border codeFrame;
    readonly Label scan = Ui.Label(L.ScanToJoin, 30, bold: true, color: Colors.White).Centered();
    readonly Label address = Ui.Label("", 44, bold: true, color: Cheese).Centered();
    readonly VerticalStackLayout questionPanel = new() { Spacing = 18, VerticalOptions = LayoutOptions.Center };
    readonly Label askedBy = Ui.Label("", 26, bold: true, color: Teal);
    readonly Label question = Ui.Label("", 54, bold: true, color: Colors.White);
    readonly VerticalStackLayout pollPanel = new() { Spacing = 16, VerticalOptions = LayoutOptions.Center };
    readonly Label pollHeading = Ui.Label(L.Poll, 22, bold: true, color: Cheese);
    readonly Label pollClock = Ui.Label("", 30, bold: true, color: Cheese);
    readonly Label pollQuestion = Ui.Label("", 44, bold: true, color: Colors.White);
    /// <summary>Ticks the time left while an open poll with a limit is on screen; null otherwise.</summary>
    IDispatcherTimer? clockTimer;
    readonly List<Bar> bars = [];
    readonly Label total = Ui.Label("", 22, color: Ui.Secondary);
    string? shownAddress;
    double scale = 1;
    int refreshing;

    public AudienceOverlay(AudienceRoom room)
    {
        this.room = room;
        this.IsVisible = false;
        this.Padding = new Thickness(60, 40);

        this.codeFrame = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 24 },
            BackgroundColor = Colors.White,
            Padding = 24,
            HorizontalOptions = LayoutOptions.Center,
            Content = this.code
        };
        this.codePanel.Children.Add(this.scan);
        this.codePanel.Children.Add(this.codeFrame);
        this.codePanel.Children.Add(this.address);

        this.question.LineBreakMode = LineBreakMode.WordWrap;
        this.questionPanel.Children.Add(Ui.Label(L.Question, 22, bold: true, color: Cheese));
        this.questionPanel.Children.Add(this.question);
        this.questionPanel.Children.Add(this.askedBy);

        this.pollQuestion.LineBreakMode = LineBreakMode.WordWrap;
        this.pollClock.HorizontalTextAlignment = TextAlignment.End;
        this.pollPanel.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { this.pollHeading.CenteredVertically().At(column: 0), this.pollClock.CenteredVertically().At(column: 1) }
        });
        this.pollPanel.Children.Add(this.pollQuestion);
        foreach (var bar in Enumerable.Range(0, AudienceRoom.MaxOptions).Select(_ => new Bar()))
        {
            this.bars.Add(bar);
            this.pollPanel.Children.Add(bar.Row);
        }
        this.pollPanel.Children.Add(this.total);

        this.Children.Add(this.codePanel);
        this.Children.Add(this.questionPanel);
        this.Children.Add(this.pollPanel);
        this.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
        {
            Breadcrumbs.Tapped("presentation.audience-hide");
            room.Hide();
        }) });

        this.SizeChanged += (_, _) => this.Resize();
        this.Loaded += (_, _) =>
        {
            this.room.Changed += this.OnChanged;
            this.Refresh();
        };
        this.Unloaded += (_, _) =>
        {
            this.room.Changed -= this.OnChanged;
            this.StopClock();
        };
    }

    /// <summary>Catches up once for however many changes came while it waited (a room voting at once).</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref this.refreshing, 1) == 1)
            return;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
        {
            Interlocked.Exchange(ref this.refreshing, 0);
            this.Refresh();
        });
    }

    void Refresh()
    {
        var screen = this.room.Screen;
        this.IsVisible = screen != AudienceScreen.None;
        this.BackgroundColor = screen == AudienceScreen.Code ? Plate : PlateWash;
        this.codePanel.IsVisible = screen == AudienceScreen.Code;
        this.questionPanel.IsVisible = screen == AudienceScreen.Question;
        this.pollPanel.IsVisible = screen == AudienceScreen.Poll;

        var join = this.room.Address;
        if (join != this.shownAddress)
        {
            this.shownAddress = join;
            this.code.Value = join ?? "";
            this.address.Text = Short(join);
        }

        if (this.room.ShownQuestion is { } asked)
        {
            this.question.Text = asked.Text;
            this.askedBy.Text = asked.Name is { } name ? $"— {name}" : "";
        }

        if (this.room.Poll is { } poll)
        {
            this.pollQuestion.Text = poll.Question;
            // Results that are hidden until the poll closes aren't drawn at all, not even as lengths.
            var shown = poll.ShowsResults;
            var correct = poll.State == PollState.Closed ? poll.Rules.Correct : null;
            var most = Math.Max(1, poll.Counts.DefaultIfEmpty(0).Max());
            foreach (var (bar, i) in this.bars.Select((b, i) => (b, i)))
                bar.Set(i < poll.Options.Count ? poll.Options[i] : null, i < poll.Counts.Count ? poll.Counts[i] : 0, poll.Total, most, shown, correct == i);
            var votes = poll.Total == 1 ? L.OneVote : L.VotesFormat(poll.Total);
            this.total.Text = shown ? votes : L.HiddenFormat(votes);
        }

        // The time left ticks only while it's on screen and running.
        if (screen == AudienceScreen.Poll && this.room.Poll is { State: PollState.Open, ClosesAt: not null })
            this.StartClock();
        else
            this.StopClock();
    }

    void StartClock()
    {
        this.TickClock();
        if (this.clockTimer != null)
            return;
        this.clockTimer = this.Dispatcher.CreateTimer();
        this.clockTimer.Interval = TimeSpan.FromMilliseconds(250);
        this.clockTimer.Tick += (_, _) => this.TickClock();
        this.clockTimer.Start();
    }

    void StopClock()
    {
        this.clockTimer?.Stop();
        this.clockTimer = null;
        this.pollClock.Text = "";
    }

    void TickClock()
    {
        var left = this.room.Poll?.Left(this.room.Now);
        this.pollClock.Text = left is { } time ? PollClock.Format(time) : "";
        this.pollClock.TextColor = left is { TotalSeconds: <= 10 } ? Salsa : Cheese;
    }

    /// <summary>Everything sized to the window: a 1080-point-high display is the size the fonts are set for.</summary>
    void Resize()
    {
        if (this.Height <= 0 || this.Width <= 0)
            return;
        var next = Math.Clamp(this.Height / 1080, 0.4, 2);
        var side = Math.Min(this.Width, this.Height) * 0.5;
        this.code.Size = (int)side;
        this.code.WidthRequest = side;
        this.code.HeightRequest = side;
        if (Math.Abs(next - this.scale) < 0.01)
            return;
        var by = next / this.scale;
        this.scale = next;
        foreach (var label in this.Descendants())
            label.FontSize *= by;
    }

    IEnumerable<Label> Descendants()
        => new[] { this.scan, this.address, this.askedBy, this.question, this.pollHeading, this.pollClock, this.pollQuestion, this.total }
            .Concat(this.bars.SelectMany(b => new[] { b.Name, b.Count }))
            .Concat(this.questionPanel.Children.OfType<Label>().Take(1));

    /// <summary>An address as people type it: without "http://" and the last slash.</summary>
    public static string Short(string? url)
    {
        if (String.IsNullOrEmpty(url))
            return "";
        var shown = url;
        foreach (var scheme in new[] { "https://", "http://" }.Where(s => shown.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
            shown = shown[scheme.Length..];
        return shown.TrimEnd('/');
    }

    /// <summary>One option's row: its name, a bar as long as its share of the votes, and the count.</summary>
    sealed class Bar
    {
        readonly BoxView fill = new() { Color = Teal, CornerRadius = 10, HeightRequest = 20, VerticalOptions = LayoutOptions.Center };
        readonly Grid track;

        public Bar()
        {
            this.Name.LineBreakMode = LineBreakMode.TailTruncation;
            this.track = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(new GridLength(0, GridUnitType.Star)), new ColumnDefinition(GridLength.Star)],
                Children = { this.fill.At(column: 0) }
            };
            this.Row = new Grid
            {
                ColumnSpacing = 18,
                ColumnDefinitions = [new ColumnDefinition(new GridLength(2, GridUnitType.Star)), new ColumnDefinition(new GridLength(3, GridUnitType.Star)), new ColumnDefinition(GridLength.Auto)],
                Children = { this.Name.CenteredVertically().At(column: 0), this.track.At(column: 1), this.Count.CenteredVertically().At(column: 2) }
            };
        }

        public Grid Row { get; }

        public Label Name { get; } = Ui.Label("", 30, bold: true, color: Colors.White);

        public Label Count { get; } = Ui.Label("", 26, color: Ui.Secondary);

        /// <summary>
        /// The option's name and votes, or hidden for an option the poll doesn't have. Its votes are left out while the
        /// results are hidden; a quiz's right answer, once it's closed, is ticked in green.
        /// </summary>
        public void Set(string? option, int count, int total, int most, bool shown, bool correct)
        {
            this.Row.IsVisible = option != null;
            this.Name.Text = correct ? $"✓ {option}" : option ?? "";
            this.Name.TextColor = correct ? Guac : Colors.White;
            this.fill.Color = correct ? Guac : Teal;
            // A share of the phones that voted: with several picks each, the shares add up to more than all of them.
            var share = total > 0 ? (double)count / total : 0;
            this.Count.Text = shown ? $"{count} · {share:P0}" : "";
            // The longest bar is the most votes, so a close vote still reads at a glance.
            var length = shown ? (double)count / most : 0;
            this.track.ColumnDefinitions[0].Width = new GridLength(length, GridUnitType.Star);
            this.track.ColumnDefinitions[1].Width = new GridLength(1 - length, GridUnitType.Star);
        }
    }
}
