using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The script, scrolling right under the camera and fading out at the edges, over a bar of controls. The bar
/// has presentation mode's switch too, so a talk can start from here; its profile is edited on the Deck tab.
/// </summary>
sealed class PrompterTab : VerticalStackLayout, IShownView
{
    const double FadeHeight = 18;

    /// <summary>The shortest the script's window gets while the panel's edge is dragged: a line or so.</summary>
    const double MinViewport = 40;

    readonly TeleprompterService prompter;
    readonly PrompterTabLocalized l;
    readonly ScrollView scroller;
    readonly VerticalStackLayout script;
    /// <summary>One label per line of the script, so the line a word is on can be found and redrawn alone.</summary>
    readonly Label[] lines;
    /// <summary>The script's window: the teleprompter's height, or what the panel's edge is being dragged to.</summary>
    double viewportHeight;
    /// <summary>The words drawn read and highlighted: up to this one.</summary>
    int shownWord = -1;

    public PrompterTab(TeleprompterService prompter, IPresentationMode presentation, Action openSettings, PrompterTabLocalized l)
    {
        this.prompter = prompter;
        this.l = l;
        this.viewportHeight = prompter.Height;
        this.Spacing = 10;

        var width = prompter.Width - Ui.PanelPadding - 8;
        this.lines = prompter.Follower.Paragraphs
            .Select(text => new Label
            {
                // A blank line still takes a line's height.
                Text = text.Length == 0 ? " " : text,
                FontSize = prompter.FontSize,
                FontAttributes = FontAttributes.Bold,
                TextColor = Ui.Text,
                LineBreakMode = LineBreakMode.WordWrap,
                LineHeight = 1.15,
                WidthRequest = width
            })
            .ToArray();
        this.script = new VerticalStackLayout { Spacing = 0 };
        foreach (var line in this.lines)
            this.script.Children.Add(line);
        // Room after the last line for it to scroll up under the camera.
        var tail = new BoxView { HeightRequest = this.viewportHeight, Color = Colors.Transparent, InputTransparent = true };
        this.script.Children.Add(tail);

        this.scroller = new ScrollView
        {
            HeightRequest = this.viewportHeight,
            Orientation = ScrollOrientation.Vertical,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = this.script
        };
        // A rebuilt tab (pause, end of script, a new text size) starts at the top. Put it back where the
        // service says once the text has a size to scroll — the timer won't while paused.
        this.script.SizeChanged += (_, _) => this.Scroll();
        this.ShowWord(follow: false);

        // The panel's colour fading to clear over the top and bottom, so lines slide in and out rather than
        // being cut. The script sits in the middle of the panel, so a gradient panel fades from about there.
        static BoxView Fade(bool top) => new()
        {
            HeightRequest = FadeHeight,
            InputTransparent = true,
            VerticalOptions = top ? LayoutOptions.Start : LayoutOptions.End,
            Background = new LinearGradientBrush(
                [new GradientStop(Ui.OpenFill.At(top ? 0.35 : 0.65), 0), new GradientStop(Ui.OpenFill.At(top ? 0.35 : 0.65).WithAlpha(0), 1)],
                new Point(0, top ? 0 : 1),
                new Point(0, top ? 1 : 0))
        };
        this.Children.Add(new Grid { Children = { this.scroller, Fade(true), Fade(false) } });

        // Dragging the panel's edge resizes the script's window as it goes; letting go keeps the new height, and the tab
        // is built again at it.
        var ownHeight = this.viewportHeight;
        SizedTab.Attach(this, by =>
        {
            var height = Math.Max(MinViewport, ownHeight + by);
            this.viewportHeight = height;
            this.scroller.HeightRequest = height;
            tail.HeightRequest = height;
            this.Scroll();
        });

        var speed = Ui.Label(this.SpeedText(prompter.Speed), 10, bold: true, color: Ui.Secondary, width: 54);
        speed.HorizontalTextAlignment = TextAlignment.Center;
        speed.VerticalOptions = LayoutOptions.Center;
        void ChangeSpeed(double delta)
        {
            // The speed isn't worth a rebuild: the label is updated here, in place.
            prompter.ChangeSpeed(delta);
            speed.Text = this.SpeedText(prompter.Speed);
        }

        var running = prompter.IsRunning;
        var transport = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.SymbolButton(running ? "pause.fill" : "play.fill", prompter.Toggle, 16, Colors.Black, running ? l.Pause : l.Play, Ui.Text, new Thickness(14, 6))
            }
        };
        // Offered when turned on in Settings: follow the voice rather than the clock.
        if (prompter.CanFollowVoice)
        {
            var listening = prompter.IsListening;
            transport.Children.Add(Ui.SymbolButton(
                "mic.fill",
                () => _ = prompter.ToggleListening(),
                15,
                listening ? Colors.White : Ui.Secondary,
                listening ? l.StopFollowingVoice : l.FollowVoice,
                listening ? Ui.Red : Ui.Raised,
                new Thickness(12, 6)));
        }

        var bar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 0,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Ui.SymbolButton("backward.end.fill", prompter.Restart, 13, Ui.Secondary, l.Restart),
                        Ui.SymbolButton("chevron.up", () => prompter.Nudge(-40), 13, Ui.Secondary, l.Back),
                        Ui.SymbolButton("chevron.down", () => prompter.Nudge(40), 13, Ui.Secondary, l.Forward),
                        this.PresentButton(presentation)
                    }
                }.At(column: 0),
                transport.At(column: 1),
                new HorizontalStackLayout
                {
                    Spacing = 0,
                    HorizontalOptions = LayoutOptions.End,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Ui.SymbolButton("tortoise.fill", () => ChangeSpeed(-4), 13, Ui.Secondary, l.Slower),
                        speed,
                        Ui.SymbolButton("hare.fill", () => ChangeSpeed(4), 13, Ui.Secondary, l.Faster),
                        Ui.SymbolButton("textformat.size.smaller", () => prompter.ChangeFontSize(-2), 13, Ui.Secondary, l.SmallerText),
                        Ui.SymbolButton("textformat.size.larger", () => prompter.ChangeFontSize(2), 13, Ui.Secondary, l.LargerText),
                        Ui.SymbolButton("square.and.pencil", openSettings, 13, Ui.Secondary, l.EditScript)
                    }
                }.At(column: 2)
            }
        };
        if (prompter.CanFollowVoice && Dictation.Problem(prompter.Speech) is { } speechProblem)
        {
            this.Children.Add(speechProblem);
        }
        else if (prompter.ListenProblem is { } problem)
        {
            var caption = Ui.Caption(problem, Ui.Orange);
            caption.HorizontalTextAlignment = TextAlignment.Center;
            this.Children.Add(caption);
        }
        this.Children.Add(Ui.Card(bar, new Thickness(6, 4)));
    }

    /// <summary>
    /// Presentation mode on or off, filled while it's on. Its tooltip says what the profile does, since the
    /// profile itself is on the Deck tab.
    /// </summary>
    Border PresentButton(IPresentationMode presentation)
    {
        var on = presentation.IsOn;
        var hint = on ? this.l.StopPresenting : this.l.StartPresentingFormat(presentation.Summary);
        var button = Ui.SymbolButton("play.rectangle.fill", presentation.Toggle, 13, on ? Colors.Black : Ui.Orange, hint, on ? Ui.Orange : null);
        button.Margin = new Thickness(4, 0, 0, 0);
        ToolTipProperties.SetText(button, hint);
        return button;
    }

    /// <summary>
    /// Draws the words read so far dimmed and the one being read highlighted, then scrolls it into view
    /// a third of the way down. Called when the reader moves on a word.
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
        for (var i = fromLine; i <= toLine && i < this.lines.Length; i++)
            this.DrawLine(i, current);

        if (follow && current >= 0 && current < words.Count)
            this.FollowWord(words[current]);
    }

    void DrawLine(int index, int current)
    {
        var label = this.lines[index];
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
                    this.Span(text[word.Start..end], Ui.Yellow, Ui.Yellow.WithAlpha(0.2f)),
                    this.Span(text[end..], Ui.Text)
                }
            };
        }
    }

    Span Span(string text, Color color, Color? background = null) => new()
    {
        Text = text,
        TextColor = color,
        BackgroundColor = background,
        FontSize = this.prompter.FontSize,
        FontAttributes = FontAttributes.Bold,
        LineHeight = 1.15
    };

    /// <summary>
    /// Where the word is: its line's top, plus how far through the line it is — the line wraps evenly, so
    /// the share of its characters before the word is close to the share of its height.
    /// </summary>
    void FollowWord(ScriptWord word)
    {
        var line = this.lines[word.Paragraph];
        if (line.Height <= 0)
            return;

        var length = Math.Max(1, this.prompter.Follower.Paragraphs[word.Paragraph].Length);
        var y = line.Y + line.Height * word.Start / length;
        this.prompter.SeekTo(y - this.viewportHeight / 3);
    }

    string SpeedText(double speed) => this.l.SpeedFormat(speed.ToString("0"));


    /// <summary>Follows the service's offset. Called on every teleprompter frame.</summary>
    public void Scroll()
    {
        var max = Math.Max(0, this.scroller.ContentSize.Height - this.viewportHeight);
        this.prompter.Measured(max);
        if (max > 0 && this.prompter.Offset >= max)
            this.prompter.ReachedEnd();

        // The voice moves a line at a time: glide there. The timer moves a little every frame already.
        _ = this.scroller.ScrollToAsync(0, Math.Min(this.prompter.Offset, max > 0 ? max : this.prompter.Offset), this.prompter.IsListening);
    }

    /// <summary>A fresh teleprompter starts at the top: back to where the script is, once it's laid out.</summary>
    public void Shown() => this.Scroll();
}
