using Notcho.Services;

namespace Notcho.Views;

/// <summary>How a <see cref="PrompterScriptView"/> draws the script: the tab's size in the notch, or the screen's.</summary>
/// <param name="Width">The width the lines wrap at.</param>
/// <param name="Height">The script's window: how much of it shows at once.</param>
/// <param name="FontSize">The text size.</param>
/// <param name="Background">What's behind it, which the top and bottom fade into.</param>
/// <param name="Leads">
/// The notch's tab: its layout is the one the speed's points are in, so it measures the script for the teleprompter on
/// every frame. The screen follows the share of the script instead, and measures only while no tab does.
/// </param>
sealed record PrompterLook(double Width, double Height, double FontSize, Color Background, bool Leads);

/// <summary>
/// The script, scrolling and fading out at its top and bottom: the words read dimmed, the one being read marked in the
/// highlight colour, a rule where a page starts. A tap on a word puts the reader there, and the wheel scrolls ahead or
/// back; the timer carries on from wherever it's left. Drawn by the Prompter tab and by the teleprompter screen.
/// </summary>
sealed class PrompterScriptView : Grid
{
    const double LineHeight = 1.15;

    readonly TeleprompterService prompter;
    readonly ScrollView scroller;
    readonly BoxView tail;
    readonly BoxView[] fades;
    /// <summary>One label per line of the script (null for a page break), so the line a word is on can be found and redrawn alone.</summary>
    readonly Label?[] lines;
    readonly string? fontFamily;
    readonly Color highlight;
    /// <summary>
    /// Behind the word being read: the highlight a fifth of the way over the script's background, worked out rather than
    /// drawn with alpha, as GTK's labels draw a span's background at full strength and the word vanished into it.
    /// </summary>
    readonly Color behindWord;
    readonly double fontSize;
    readonly bool leads;
    /// <summary>The script's window: its height, or what the panel's edge is being dragged to.</summary>
    double viewportHeight;
    /// <summary>The words drawn read and highlighted: up to this one.</summary>
    int shownWord = -1;
    /// <summary>The teleprompter took this view's measure last: its points are the place's, and it follows the word itself.</summary>
    bool measures;

    public PrompterScriptView(TeleprompterService prompter, PrompterSettings settings, PrompterLook look)
    {
        this.prompter = prompter;
        this.fontSize = look.FontSize;
        this.leads = look.Leads;
        this.viewportHeight = look.Height;
        this.fontFamily = FontFamily(settings.TeleprompterFont);
        this.highlight = Highlight(settings.TeleprompterHighlight);
        this.behindWord = Mix(look.Background, this.highlight, 0.2f);

        this.lines = prompter.Follower.Paragraphs
            .Select(text => ScriptWordsLine(text) ? this.Line(text, look.Width) : null)
            .ToArray();
        var script = new VerticalStackLayout { Spacing = 0 };
        foreach (var (line, index) in this.lines.Select((line, index) => (line, index)))
            script.Children.Add(line ?? PageRule(look.Width, look.FontSize, index));
        // Room after the last line for it to scroll up out of sight.
        this.tail = new BoxView { HeightRequest = this.viewportHeight, Color = Colors.Transparent, InputTransparent = true };
        script.Children.Add(this.tail);

        this.scroller = new ScrollView
        {
            HeightRequest = this.viewportHeight,
            Orientation = ScrollOrientation.Vertical,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = script
        };
        // A rebuilt view (pause, a new text size) starts at the top. Put back where the teleprompter says once the text has
        // a size to scroll: the timer won't while paused.
        script.SizeChanged += (_, _) => this.Scroll();
        this.ShowWord(follow: false);

        // The wheel scrolls ahead or back, a line a notch; the timer carries on from there.
        Ui.Platform.TrackScroll(this.scroller, notches =>
        {
            var max = this.ScrollRange;
            if (max > 0)
                prompter.SeekToProgress(prompter.Progress + notches * this.fontSize * LineHeight / max);
        });

        this.fades = [Fade(look.Background, top: true, look.FontSize), Fade(look.Background, top: false, look.FontSize)];
        this.Children.Add(this.scroller);
        foreach (var fade in this.fades)
            this.Children.Add(fade);

        if (look.Leads)
            prompter.WordInView = this.WordInView;
    }

    /// <summary>A line or word was tapped: the tab takes the keyboard for the keys while reading.</summary>
    public event EventHandler? Tapped;

    /// <summary>The script's typeface by the name each head knows it by; null for the system's own.</summary>
    public static string? FontFamily(PrompterFont font) => font switch
    {
        PrompterFont.Serif => OperatingSystem.IsLinux() ? "Serif" : "Georgia",
        PrompterFont.Mono => OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsLinux() ? "Monospace" : "Menlo",
        _ => null
    };

    public static Color Highlight(PrompterHighlight colour) => colour switch
    {
        PrompterHighlight.White => Colors.White,
        PrompterHighlight.Green => Ui.Green,
        PrompterHighlight.Blue => Ui.Blue,
        PrompterHighlight.Pink => Ui.Pink,
        PrompterHighlight.Orange => Ui.Orange,
        _ => Ui.Yellow
    };

    /// <summary>Not a page break: a line drawn as words (a blank line included).</summary>
    static bool ScriptWordsLine(string text) => !ScriptFollower.IsPageBreak(text);

    Label Line(string text, double width)
    {
        var label = new Label
        {
            // A blank line still takes a line's height.
            Text = text.Length == 0 ? " " : text,
            FontSize = this.fontSize,
            FontFamily = this.fontFamily,
            FontAttributes = FontAttributes.Bold,
            TextColor = Ui.Text,
            LineBreakMode = LineBreakMode.WordWrap,
            LineHeight = LineHeight,
            WidthRequest = width
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            Breadcrumbs.Tapped("prompter.line");
            this.OnTapped(label, e.GetPosition(label));
        };
        label.GestureRecognizers.Add(tap);
        return label;
    }

    /// <summary>Where a page starts: a short rule, with the page's number, in place of the line of dashes.</summary>
    View PageRule(double width, double size, int paragraph)
    {
        var page = this.prompter.Follower.PageStarts.Count(start => start <= paragraph + 1);
        var thickness = Math.Max(1, Math.Round(size / 24));
        BoxView Rule() => new() { HeightRequest = thickness, Color = Ui.Secondary.WithAlpha(0.5f), VerticalOptions = LayoutOptions.Center };
        var number = Ui.Label(page.ToString(), Math.Max(10, size * 0.45), bold: true, color: Ui.Secondary);
        number.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            WidthRequest = width,
            HeightRequest = size * LineHeight,
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { Rule().At(column: 0), number.At(column: 1), Rule().At(column: 2) }
        };
    }

    /// <summary>
    /// The panel's colour fading to clear over the top and bottom, so lines slide in and out rather than being cut. The
    /// notch's script sits in the middle of a gradient panel, so it fades from about there.
    /// </summary>
    static BoxView Fade(Color background, bool top, double size) => new()
    {
        HeightRequest = Math.Max(18, size * 0.9),
        InputTransparent = true,
        VerticalOptions = top ? LayoutOptions.Start : LayoutOptions.End,
        Background = new LinearGradientBrush(
            [new GradientStop(background, 0), new GradientStop(background.WithAlpha(0), 1)],
            new Point(0, top ? 0 : 1),
            new Point(0, top ? 1 : 0))
    };

    /// <summary>The script's window resized as the panel's edge is dragged.</summary>
    public void Resize(double height)
    {
        this.viewportHeight = height;
        this.scroller.HeightRequest = height;
        this.tail.HeightRequest = height;
        this.Scroll();
    }

    /// <summary>How far the script scrolls before it's all gone by.</summary>
    double ScrollRange => Math.Max(0, this.scroller.ContentSize.Height - this.viewportHeight);

    /// <summary>
    /// A tap's place on a line, as a share of its text: its row among the line's wrapped rows, and how far along that row.
    /// A line wraps evenly enough for that to land on the word, or the one beside it.
    /// </summary>
    void OnTapped(Label label, Point? at)
    {
        var index = Array.IndexOf(this.lines, label);
        if (index < 0 || at is not { } point || label.Height <= 0 || label.Width <= 0)
            return;
        var rows = Math.Max(1, (int)Math.Round(label.Height / (this.fontSize * LineHeight)));
        var row = Math.Clamp((int)(point.Y / (label.Height / rows)), 0, rows - 1);
        var share = (row + Math.Clamp(point.X / label.Width, 0, 1)) / rows;
        var word = this.prompter.Follower.WordAt(index, share);
        if (word >= 0)
            this.prompter.JumpTo(word);
        this.Tapped?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The word at the reading line, a third of the way down the window: where the timer has carried the reader. At the
    /// top of the script the line starts at the first word and moves down to its place as the script scrolls, since
    /// nothing above it has been read yet.
    /// </summary>
    int WordInView()
    {
        var y = this.prompter.Offset + Math.Min(this.prompter.Offset, this.viewportHeight / 3);
        var line = this.lines
            .Select((label, index) => (label, index))
            .Where(l => l.label != null && l.label.Height > 0)
            .FirstOrDefault(l => y < l.label!.Y + l.label.Height);
        if (line.label == null)
            return this.prompter.Follower.Words.Count - 1;
        return this.prompter.Follower.WordAt(line.index, (y - line.label.Y) / line.label.Height);
    }

    /// <summary>
    /// Draws the words read so far dimmed and the one being read highlighted, then scrolls it into view a third of the
    /// way down. Called when the reader moves on a word.
    /// </summary>
    public void ShowWord(bool follow = true)
    {
        var words = this.prompter.Follower.Words;
        var current = this.prompter.Follower.Current;
        var was = this.shownWord;
        this.shownWord = current;

        int Line(int word) => word >= 0 && word < words.Count ? words[word].Paragraph : -1;
        var fromLine = Math.Max(0, Math.Min(Line(was), Line(current)));
        var toLine = Math.Max(Line(was), Line(current));
        // Only the lines between the old word and the new one change.
        foreach (var i in Enumerable.Range(fromLine, Math.Max(0, Math.Min(toLine, this.lines.Length - 1) - fromLine + 1)).Where(i => this.lines[i] != null))
            this.DrawLine(i, current);

        if (follow && current >= 0 && current < words.Count)
            this.FollowWord(words[current]);
    }

    void DrawLine(int index, int current)
    {
        var label = this.lines[index]!;
        var words = this.prompter.Follower.Words;
        var text = this.prompter.Follower.Paragraphs[index];
        var word = current >= 0 && current < words.Count ? words[current] : null;

        if (word == null || index > word.Paragraph)
        {
            label.FormattedText = null;
            label.TextColor = Ui.Text;
        }
        else if (index < word.Paragraph)
        {
            label.FormattedText = null;
            label.TextColor = Ui.Secondary;
        }
        else
        {
            var end = word.Start + word.Length;
            label.FormattedText = new FormattedString
            {
                Spans =
                {
                    this.Span(text[..word.Start], Ui.Secondary),
                    this.Span(text[word.Start..end], this.highlight, this.behindWord),
                    this.Span(text[end..], Ui.Text)
                }
            };
        }
    }

    /// <summary>An opaque colour <paramref name="share"/> of the way from <paramref name="under"/> to <paramref name="over"/>.</summary>
    static Color Mix(Color under, Color over, float share) => new(
        under.Red + (over.Red - under.Red) * share,
        under.Green + (over.Green - under.Green) * share,
        under.Blue + (over.Blue - under.Blue) * share);

    Span Span(string text, Color color, Color? background = null) => new()
    {
        Text = text,
        TextColor = color,
        BackgroundColor = background,
        FontSize = this.fontSize,
        FontFamily = this.fontFamily,
        FontAttributes = FontAttributes.Bold,
        LineHeight = LineHeight
    };

    /// <summary>
    /// Where the word is: its line's top, plus how far through the line it is (the line wraps evenly, so the share of its
    /// characters before the word is close to the share of its height). Only the view the place is measured in moves it;
    /// the other follows the share.
    /// </summary>
    void FollowWord(ScriptWord word)
    {
        if (!this.measures || this.lines[word.Paragraph] is not { Height: > 0 } line)
            return;
        var length = Math.Max(1, this.prompter.Follower.Paragraphs[word.Paragraph].Length);
        var y = line.Y + line.Height * word.Start / length;
        this.prompter.SeekTo(y - this.viewportHeight / 3);
    }

    /// <summary>Follows the teleprompter's place. Called on every frame while it scrolls.</summary>
    public void Scroll()
    {
        var max = this.ScrollRange;
        this.measures = this.prompter.Measured(max, this.fontSize, this.leads);
        var to = this.measures ? this.prompter.Offset : this.prompter.Progress * max;

        // The voice moves a line at a time: glide there. The timer moves a little every frame already.
        _ = this.scroller.ScrollToAsync(0, Math.Min(to, max > 0 ? max : to), this.prompter.IsListening && this.prompter.Guidance == PrompterGuidance.Words);
    }

    /// <summary>Lets the teleprompter go when the tab does: the reading line is the next tab's to say.</summary>
    public void Release()
    {
        if (this.prompter.WordInView == this.WordInView)
            this.prompter.WordInView = null;
    }
}
