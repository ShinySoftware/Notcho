namespace Notcho.Chips;

/// <summary>What a slide show shows in place of the slide: PowerPoint's B and W keys.</summary>
public enum ShowScreen { Slide, Black, White }

/// <summary>The deck open in Notcho, shown or not.</summary>
/// <param name="DeckId">A hash of the file's path and modified time, so pictures of two decks never mix.</param>
public sealed record OpenDeck(string DeckId, string Title, int Count);

/// <summary>Notcho's running slide show, as the deck keys and the phone see it.</summary>
/// <param name="Slide">The deck index of the slide on screen (hidden slides counted).</param>
/// <param name="Position">One-based place among the slides the show plays (hidden ones left out): the 4 of "4 of 12".</param>
/// <param name="Count">How many slides the show plays.</param>
/// <param name="Click">The animation click the slide is at: 0 before the first.</param>
/// <param name="Previous">The deck index of the slide before, or null on the first.</param>
/// <param name="Next">The deck index of the slide the next advance shows, or null on the last.</param>
/// <param name="AtEnd">Past the last slide, on the end screen.</param>
/// <param name="SlideElapsed">How long the slide on screen has been up, on the show's timer (so it pauses with it).</param>
public sealed record PresenterShow(
    string DeckId,
    string Title,
    int Slide,
    int Position,
    int Count,
    int Click,
    ShowScreen Screen,
    string? Notes,
    string? SlideTitle,
    int? Previous,
    int? Next,
    string? NextTitle,
    TimeSpan Elapsed,
    bool TimerPaused,
    bool AtEnd = false,
    TimeSpan SlideElapsed = default);

/// <summary>
/// Notcho's own slide show (the Presentation chip's), for other chips: the Deck's slide keys drive it when one runs and
/// press keystrokes in the app in front when none does. Registered with the Presentation chip; on a head that can't show
/// a slide show (no <see cref="Platform.IShowWindows"/>) nothing ever opens, so <see cref="Open"/> stays null.
/// </summary>
/// <remarks>Every member can be called from any thread; the show itself moves on the main thread.</remarks>
public interface ISlideShows
{
    /// <summary>The running show, or null when none runs.</summary>
    PresenterShow? Current { get; }

    /// <summary>
    /// The display the running show fills, or null when none runs or it's in a window: the Deck's Draw page draws over it,
    /// with the slide behind the phone's finger.
    /// </summary>
    Platform.ShowDisplay? Screen => null;

    /// <summary>The open deck, or null.</summary>
    OpenDeck? Open { get; }

    /// <summary>
    /// Starts the open deck: full screen on the chosen display, or in a window. Null for <paramref name="windowed"/> is
    /// the Presentation tab's Full screen switch, which the phone shares.
    /// </summary>
    void Start(int? slide = null, bool? windowed = null);

    void End();

    /// <summary>The next animation click, or the next slide.</summary>
    void Next();

    void Previous();

    /// <summary>Jumps to a deck index; one outside the deck is ignored.</summary>
    void GoTo(int slide);

    void SetScreen(ShowScreen screen);

    void PauseTimer(bool paused);

    void ResetTimer();

    /// <summary>The show started, ended, or moved (slide, click, screen, timer), or a deck opened or closed. On the main thread.</summary>
    event EventHandler? Changed;

    /// <summary>
    /// The presenter notes of a .pptx or .ppsx, a slide at a time in the order the show plays them (hidden slides left
    /// out), without opening it as the show: for the teleprompter's script. Null when the file can't be read.
    /// </summary>
    Task<IReadOnlyList<SlideNotes>?> ReadNotesAsync(string path) => Task.FromResult<IReadOnlyList<SlideNotes>?>(null);
}

/// <summary>One slide's presenter notes.</summary>
/// <param name="Title">The slide's title, or null.</param>
/// <param name="Notes">Its notes, or null when it has none.</param>
public sealed record SlideNotes(string? Title, string? Notes);
