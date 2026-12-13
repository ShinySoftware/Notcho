using Shiny.Controls.Office.Presentation;

namespace Notcho.Services;

/// <summary>
/// One running slide show: the one <see cref="SlideShowController"/> every surface draws and every input drives (the
/// audience window, the presenter window, the keys, the deck, later the phone), with what Notcho adds round it: a timer
/// that resets, the keys, and the state as a <see cref="PresenterShow"/>. Nothing here touches a screen, so a test drives
/// it with a fake clock.
/// </summary>
/// <remarks>Used on the main thread.</remarks>
public sealed class SlideShowSession
{
    readonly ShowKeys keys = new();
    /// <summary>The controller's elapsed time when the timer was last reset: its own clock can't be reset.</summary>
    TimeSpan resetAt;
    /// <summary>The controller's elapsed time when the slide on screen came up, and which slide that was.</summary>
    TimeSpan slideAt;
    int slideShown;
    bool ended;

    public SlideShowSession(SlideDeck deck, string deckId, string title, int startSlide, Func<TimeSpan>? clock = null)
    {
        this.Deck = deck;
        this.DeckId = deckId;
        this.Title = title;
        this.Controller = new SlideShowController(deck, startSlide, clock);
        this.slideShown = this.Controller.SlideIndex;
        this.slideAt = this.Controller.Elapsed;
        this.Controller.Changed += (_, _) =>
        {
            // A new slide starts its own timer; a click or a black screen on the same slide doesn't.
            if (this.Controller.SlideIndex != this.slideShown)
            {
                this.slideShown = this.Controller.SlideIndex;
                this.slideAt = this.Controller.Elapsed;
            }
            this.Changed?.Invoke(this, EventArgs.Empty);
        };
        // Past the end screen, or a link to "End Show".
        this.Controller.Ended += (_, _) => this.End();
    }

    public SlideDeck Deck { get; }

    public string DeckId { get; }

    public string Title { get; }

    public SlideShowController Controller { get; }

    /// <summary>A slide number being typed in a show window, to show while it's typed.</summary>
    public string Typed => this.keys.Typed;

    public bool IsEnded => this.ended;

    /// <summary>The slide, click, screen or timer changed. Not raised for the timer's ticking.</summary>
    public event EventHandler? Changed;

    /// <summary>The show is over: Esc, End, or past the end screen. Raised once.</summary>
    public event EventHandler? Ended;

    public TimeSpan Elapsed => this.Controller.Elapsed - this.resetAt;

    /// <summary>How long the slide on screen has been up, on the show's timer: it pauses with it, and isn't reset with it.</summary>
    public TimeSpan SlideElapsed => this.Controller.Elapsed - this.slideAt;

    /// <summary>The show now, for the deck keys, the presenter window and the phone.</summary>
    public PresenterShow State()
    {
        var c = this.Controller;
        var slides = this.Deck.Slides;
        var (position, count) = c.Progress;
        var order = c.Order;
        var at = order.IndexOf(c.SlideIndex);
        int? previous = at > 0 ? order[at - 1] : null;
        var next = c.NextSlideIndex;
        var current = c.Current;
        return new PresenterShow(
            this.DeckId,
            this.Title,
            c.SlideIndex,
            position,
            count,
            c.Click,
            (ShowScreen)c.Screen,
            current?.Notes,
            current?.Title,
            previous,
            next,
            next is { } n ? slides[n].Title : null,
            this.Elapsed,
            c.IsPaused,
            c.IsAtEnd,
            this.SlideElapsed);
    }

    public void Next(bool fromClick = false)
    {
        if (!this.ended)
            this.Controller.Next(fromClick);
    }

    public void Previous()
    {
        if (!this.ended)
            this.Controller.Previous();
    }

    /// <summary>Jumps to a deck index, without the slide's transition (as PowerPoint jumps).</summary>
    public void GoTo(int slide)
    {
        if (!this.ended && slide >= 0 && slide < this.Deck.Slides.Count)
            this.Controller.GoTo(slide, transition: false);
    }

    /// <summary>Jumps to the <paramref name="position"/>th slide the show plays (one-based, as typed or as "4 of 12" counts).</summary>
    public void GoToPosition(int position)
    {
        var order = this.Controller.Order;
        if (position >= 1 && position <= order.Count)
            this.GoTo(order[position - 1]);
    }

    public void SetScreen(ShowScreen screen)
    {
        if (!this.ended)
            this.Controller.SetScreen((SlideShowScreen)screen);
    }

    /// <summary>Black (or white) on, or back to the slide if it's already showing.</summary>
    public void ToggleScreen(ShowScreen screen)
        => this.SetScreen((ShowScreen)this.Controller.Screen == screen ? ShowScreen.Slide : screen);

    public void PauseTimer(bool paused)
    {
        if (this.Controller.IsPaused != paused)
            this.Controller.TogglePause();
    }

    /// <summary>The timer back to nought, paused or not.</summary>
    public void ResetTimer()
    {
        this.resetAt = this.Controller.Elapsed;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A key pressed in a show window; false when it isn't the show's.</summary>
    public bool Key(string key)
    {
        var (command, slide, used) = this.keys.Press(key);
        switch (command)
        {
            case ShowCommand.Next:
                this.Next();
                break;
            case ShowCommand.Previous:
                this.Previous();
                break;
            case ShowCommand.First:
                this.Controller.First();
                break;
            case ShowCommand.Last:
                this.Controller.Last();
                break;
            case ShowCommand.Black:
                this.ToggleScreen(ShowScreen.Black);
                break;
            case ShowCommand.White:
                this.ToggleScreen(ShowScreen.White);
                break;
            case ShowCommand.GoTo:
                this.GoToPosition(slide);
                break;
            case ShowCommand.End:
                this.End();
                break;
            default:
                // A digit: the number being typed shows in the presenter window.
                if (used)
                    this.Changed?.Invoke(this, EventArgs.Empty);
                break;
        }
        return used;
    }

    public void End()
    {
        if (this.ended)
            return;
        this.ended = true;
        this.Ended?.Invoke(this, EventArgs.Empty);
    }
}
