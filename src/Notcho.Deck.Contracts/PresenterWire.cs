using System.Text.Json.Serialization;

namespace Notcho.Deck;

// The presenter module's socket: the phone app's Prompter page (Slides mode) following Notcho's own slide show, driving
// it, and loading decks onto the computer. JSON text frames, one object each, "t" first, like the teleprompter's; the
// token frame before them is the server's (DeckSockets.Auth). The phone never sees a path or the deck itself: decks are
// named by hashes, and their slides come as pictures through the module's files (PresenterFiles).

/// <summary>A frame from the computer. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="PresenterMessages"/>.</param>
/// <param name="Show">The running show, in <see cref="PresenterMessages.Show"/>.</param>
/// <param name="Loaded">The deck open on the computer, if any, in <see cref="PresenterMessages.Idle"/>.</param>
/// <param name="NotesOff">The computer keeps the notes (and the pictures) off phones, in show and idle.</param>
/// <param name="Problem">Why the last deck wasn't opened or started, in idle: one of <see cref="PresenterReasons"/>.</param>
/// <param name="Items">The recent decks, newest first, in <see cref="PresenterMessages.Recents"/>.</param>
/// <param name="Uploads">The computer takes decks from paired phones, in recents.</param>
/// <param name="MaxUpload">The largest deck it takes, in bytes, in recents.</param>
/// <param name="Screen">Full screen and the display, in <see cref="PresenterMessages.Screen"/>.</param>
/// <param name="Upload">One of this phone's uploads, in <see cref="PresenterMessages.Upload"/>.</param>
public sealed record PresenterFrame(
    string T,
    PresenterShowView? Show = null,
    PresenterDeckView? Loaded = null,
    bool NotesOff = false,
    string? Problem = null,
    IReadOnlyList<PresenterRecent>? Items = null,
    bool Uploads = false,
    long MaxUpload = 0,
    PresenterScreenView? Screen = null,
    PresenterUploadView? Upload = null);

/// <summary>The running show, as a phone draws it. The phone runs the timer on from <see cref="ElapsedMs"/> itself.</summary>
/// <param name="Deck">The open deck's id: the pictures' names start with it, so two decks' never mix.</param>
/// <param name="Slide">The deck index of the slide on screen.</param>
/// <param name="Pos">One-based place among the slides the show plays: the 4 of "4 of 12".</param>
/// <param name="Count">How many slides the show plays (hidden ones left out).</param>
/// <param name="Total">How many slides the deck has (hidden ones counted): the limit for a go to.</param>
/// <param name="Click">The animation click the slide is at.</param>
/// <param name="Screen">What's showing: one of <see cref="PresenterScreens"/>.</param>
/// <param name="Notes">The slide's notes; left out when the computer keeps them off phones.</param>
/// <param name="Prev">The deck index of the slide before, or null on the first.</param>
/// <param name="Next">The deck index of the slide the next advance shows, or null on the last.</param>
/// <param name="Order">The deck indexes the show plays, in order: the slide strip.</param>
/// <param name="ElapsedMs">The timer when this was sent.</param>
/// <param name="AtEnd">Past the last slide, on the end screen.</param>
public sealed record PresenterShowView(
    string Deck,
    string Title,
    int Slide,
    int Pos,
    int Count,
    int Total,
    int Click,
    string Screen,
    string? Notes,
    string? SlideTitle,
    int? Prev,
    int? Next,
    string? NextTitle,
    IReadOnlyList<int> Order,
    long ElapsedMs,
    bool Paused,
    bool AtEnd);

/// <summary>The deck open on the computer, shown or not.</summary>
/// <param name="First">The deck index of the first slide the show plays: the card's picture.</param>
/// <param name="FromPhone">Uploaded from a phone (it's deleted when it leaves the recent decks).</param>
/// <param name="Warnings">What the renderer can't draw as PowerPoint does, in the renderer's words.</param>
public sealed record PresenterDeckView(string Deck, string Title, int Count, int First, bool FromPhone, IReadOnlyList<string> Warnings);

/// <summary>A recent deck on the computer, by a hash of its path.</summary>
/// <param name="Count">Its slides, once its first slide has been drawn; 0 until then.</param>
public sealed record PresenterRecent(string Id, string Title, int Count, bool FromPhone, bool Open);

/// <summary>A display the show can go on.</summary>
public sealed record PresenterDisplay(string Id, string Name, bool BuiltIn);

/// <summary>Where the show goes: full screen or in a window, and on which display.</summary>
/// <param name="Display">The display picked, by id; empty for automatic.</param>
public sealed record PresenterScreenView(bool FullScreen, string Display, IReadOnlyList<PresenterDisplay> Displays);

/// <summary>What became of one upload, by its tus id (the last part of its address).</summary>
/// <param name="State">One of <see cref="PresenterUploadStates"/>.</param>
/// <param name="Reason">Why it was refused: one of <see cref="PresenterReasons"/>.</param>
public sealed record PresenterUploadView(string Id, string State, string? Reason = null);

/// <summary>A frame from the phone: a command.</summary>
/// <param name="Do">One of <see cref="PresenterCommands"/>.</param>
/// <param name="Slide">The deck index, for <see cref="PresenterCommands.GoTo"/>.</param>
/// <param name="Recent">A recent deck's id, for <see cref="PresenterCommands.OpenRecent"/>.</param>
/// <param name="On">For <see cref="PresenterCommands.FullScreen"/>.</param>
/// <param name="Display">A display's id (empty for automatic), for <see cref="PresenterCommands.Display"/>.</param>
public sealed record PresenterDo(string T, string? Do = null, int? Slide = null, string? Recent = null, bool? On = null, string? Display = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(PresenterFrame))]
[JsonSerializable(typeof(PresenterDo))]
public sealed partial class PresenterJson : JsonSerializerContext;

/// <summary>Where the presenter module lives.</summary>
public static class PresenterRoutes
{
    /// <summary>The presenter module's id (the Presentation chip's): the Prompter page's second module.</summary>
    public const string Module = "presenter";

    public const string Socket = DeckRoutes.ModulePrefix + Module;

    /// <summary>Its tus endpoint, for a deck uploaded from the phone.</summary>
    public const string Uploads = DeckRoutes.ModulePrefix + Module + DeckRoutes.UploadSegment;
}

/// <summary>
/// The pictures a phone can fetch from the presenter module (<c>/api/p/presenter/f/{name}</c>): a slide of the open deck,
/// or a recent deck's first slide. Widths snap to 160, 240 or 480.
/// </summary>
public static class PresenterFiles
{
    public static readonly IReadOnlyList<int> Widths = [160, 240, 480];

    /// <summary><c>{deck}-{slide}-{width}.webp</c>.</summary>
    public static string Slide(string deck, int slide, int width) => $"{deck}-{slide}-{width}.webp";

    /// <summary><c>recent-{id}-160.webp</c>.</summary>
    public static string Recent(string id) => $"recent-{id}-160.webp";

    /// <summary>A slide picture's name read back; null for anything else.</summary>
    public static (string Deck, int Slide, int Width)? ParseSlide(string name)
    {
        var parts = Stem(name)?.Split('-');
        if (parts is not { Length: 3 } || !IsId(parts[0]) || !Int32.TryParse(parts[1], out var slide) || !Int32.TryParse(parts[2], out var width) || slide < 0 || width <= 0)
            return null;
        return (parts[0], slide, width);
    }

    /// <summary>A recent deck's picture name read back to its id; null for anything else.</summary>
    public static string? ParseRecent(string name)
    {
        var parts = Stem(name)?.Split('-');
        return parts is { Length: 3 } && parts[0] == "recent" && IsId(parts[1]) && parts[2] == "160" ? parts[1] : null;
    }

    /// <summary>A deck's id: lower-case hex, as the computer makes them.</summary>
    public static bool IsId(string id) => id.Length is > 0 and <= 64 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    static string? Stem(string name) => name.EndsWith(".webp", StringComparison.Ordinal) ? name[..^".webp".Length] : null;
}

/// <summary>The kinds of frame on the presenter socket.</summary>
public static class PresenterMessages
{
    /// <summary>Phone to computer: a command.</summary>
    public const string Do = "do";

    /// <summary>Computer to phone: the running show. On connecting, and on every change (slide, click, screen, timer).</summary>
    public const string Show = "show";

    /// <summary>Computer to phone: no show runs, and the deck that's open, if any.</summary>
    public const string Idle = "idle";

    /// <summary>Computer to phone: the recent decks and whether uploads are on. On connecting and when they change.</summary>
    public const string Recents = "recents";

    /// <summary>Computer to phone: full screen, the display, and the displays. On connecting and when any of them change.</summary>
    public const string Screen = "screen";

    /// <summary>Computer to phone: what became of an upload, to the phone that sent it.</summary>
    public const string Upload = "upload";
}

/// <summary>What a phone can ask of the show.</summary>
public static class PresenterCommands
{
    public const string Next = "next";
    public const string Previous = "previous";
    /// <summary>Go to <see cref="PresenterDo.Slide"/>, a deck index (kept to the deck).</summary>
    public const string GoTo = "goto";
    public const string Black = "black";
    public const string White = "white";
    /// <summary>Back to the slide from black or white.</summary>
    public const string Normal = "normal";
    public const string Start = "start";
    public const string End = "end";
    public const string Pause = "pause";
    public const string Resume = "resume";
    public const string Reset = "reset";
    /// <summary>Open <see cref="PresenterDo.Recent"/> on the computer: its card, not the show.</summary>
    public const string OpenRecent = "openRecent";
    /// <summary>Close the open deck (not during a show).</summary>
    public const string Close = "close";
    /// <summary>Full screen on or off (<see cref="PresenterDo.On"/>), before or during a show.</summary>
    public const string FullScreen = "fullScreen";
    /// <summary>The display for the slides (<see cref="PresenterDo.Display"/>), before or during a show.</summary>
    public const string Display = "display";
}

/// <summary>What the show shows in place of the slide.</summary>
public static class PresenterScreens
{
    public const string Slide = "slide";
    public const string Black = "black";
    public const string White = "white";
}

/// <summary>Where an upload stands.</summary>
public static class PresenterUploadStates
{
    /// <summary>Every byte is in; the computer is checking and reading it.</summary>
    public const string Checking = "checking";
    /// <summary>Its card is open on the computer.</summary>
    public const string Opened = "opened";
    /// <summary>Refused, and deleted: see the reason.</summary>
    public const string Refused = "refused";
}

/// <summary>Why a deck wasn't opened or started; the phone says it in its own language.</summary>
public static class PresenterReasons
{
    public const string Missing = "missing";
    public const string NotADeck = "notADeck";
    public const string Macros = "macros";
    public const string TooBig = "tooBig";
    public const string Damaged = "damaged";
    public const string ZipBomb = "zipBomb";
    public const string Timeout = "timeout";
    /// <summary>A show is running: end it first.</summary>
    public const string ShowRunning = "showRunning";
    public const string NoDeck = "noDeck";
    public const string UploadsOff = "uploadsOff";
}

/// <summary>The commands, as the computer runs them.</summary>
public enum PresenterAction
{
    Next,
    Previous,
    GoTo,
    Black,
    White,
    Normal,
    Start,
    End,
    Pause,
    Resume,
    Reset,
    OpenRecent,
    Close,
    FullScreen,
    Display
}

/// <summary>One command from a phone, read and checked for shape (what it names is checked against the computer's state).</summary>
public sealed record PresenterCommand(PresenterAction Action, int Slide = 0, string? Recent = null, bool On = false, string? Display = null)
{
    /// <summary>The longest display id taken: the computer's are a few dozen characters.</summary>
    const int MaxDisplay = 200;

    /// <summary>A do frame as a command; null for anything else, an unknown command, or one missing what it needs.</summary>
    public static PresenterCommand? From(PresenterDo frame)
    {
        if (frame.T != PresenterMessages.Do)
            return null;
        return frame.Do switch
        {
            PresenterCommands.Next => new(PresenterAction.Next),
            PresenterCommands.Previous => new(PresenterAction.Previous),
            PresenterCommands.GoTo => frame.Slide is { } slide && slide >= 0 ? new(PresenterAction.GoTo, Slide: slide) : null,
            PresenterCommands.Black => new(PresenterAction.Black),
            PresenterCommands.White => new(PresenterAction.White),
            PresenterCommands.Normal => new(PresenterAction.Normal),
            PresenterCommands.Start => new(PresenterAction.Start),
            PresenterCommands.End => new(PresenterAction.End),
            PresenterCommands.Pause => new(PresenterAction.Pause),
            PresenterCommands.Resume => new(PresenterAction.Resume),
            PresenterCommands.Reset => new(PresenterAction.Reset),
            PresenterCommands.OpenRecent => frame.Recent is { } recent && PresenterFiles.IsId(recent) ? new(PresenterAction.OpenRecent, Recent: recent) : null,
            PresenterCommands.Close => new(PresenterAction.Close),
            PresenterCommands.FullScreen => frame.On is { } on ? new(PresenterAction.FullScreen, On: on) : null,
            PresenterCommands.Display => frame.Display is { Length: <= MaxDisplay } display ? new(PresenterAction.Display, Display: display) : null,
            _ => null
        };
    }
}
