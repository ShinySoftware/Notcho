using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The presenter module's hub: the phone app's Prompter page (Slides mode) following Notcho's own slide show, driving it,
// and loading decks onto the computer. The phone never sees a path or the deck itself: decks are named by hashes, and
// their slides come as pictures through the module's files (PresenterFiles), and decks go up through its uploads (tus),
// both plain HTTP beside the hub.

/// <summary>
/// Notcho's slide show as a phone follows and drives it, at <c>/api/p/presenter</c> (<see cref="PresenterRoutes.Module"/>).
/// The phone joins once connected; from then it hears the stage, the recents and the screen (all three on joining, then
/// each when it changes), and what became of its own uploads.
/// </summary>
[UniversalHubContract]
public interface IPresenterHub
{
    /// <summary>Start following: the stage, the recents and the screen come at once.</summary>
    Task Join();

    /// <summary>A command from the phone, checked for shape (<see cref="PresenterCommand.Checked"/>) and against the computer.</summary>
    Task Do(PresenterCommand command);

    /// <summary>The running show, or that none runs (and the deck that's open). Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<PresenterStage> StageChanged;

    /// <summary>The recent decks, and whether the computer takes decks from phones. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<PresenterRecents> RecentsChanged;

    /// <summary>Full screen, the slides' displays and the presenter's, and the displays. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<PresenterScreenView> ScreenChanged;

    /// <summary>What became of one of this phone's uploads.</summary>
    event Action<PresenterUploadView> UploadChanged;
}

/// <summary>What's on: the running show, or none (and the deck that's open, if any).</summary>
/// <param name="Show">The running show; null when none runs.</param>
/// <param name="Loaded">The deck open on the computer, if any, when no show runs.</param>
/// <param name="NotesOff">The computer keeps the notes (and the pictures) off phones.</param>
/// <param name="Problem">Why the last deck wasn't opened or started, when no show runs: one of <see cref="PresenterReasons"/>.</param>
public sealed record PresenterStage(PresenterShowView? Show, PresenterDeckView? Loaded, bool NotesOff, string? Problem);

/// <summary>The recent decks on the computer.</summary>
/// <param name="Items">Newest first.</param>
/// <param name="Uploads">The computer takes decks from paired phones.</param>
/// <param name="MaxUpload">The largest deck it takes, in bytes.</param>
public sealed record PresenterRecents(IReadOnlyList<PresenterRecent> Items, bool Uploads, long MaxUpload);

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
/// <param name="SlideMs">How long the slide on screen had been up when this was sent; runs on and pauses with the timer.</param>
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
    bool AtEnd,
    long SlideMs = 0);

/// <summary>The deck open on the computer, shown or not.</summary>
/// <param name="First">The deck index of the first slide the show plays: the card's picture.</param>
/// <param name="FromPhone">Uploaded from a phone (it's deleted when it leaves the recent decks).</param>
/// <param name="Warnings">What the renderer can't draw as PowerPoint does, in the renderer's words.</param>
public sealed record PresenterDeckView(string Deck, string Title, int Count, int First, bool FromPhone, IReadOnlyList<string> Warnings);

/// <summary>A recent deck on the computer, by a hash of its path.</summary>
/// <param name="Count">Its slides, once its first slide has been drawn; 0 until then.</param>
public sealed record PresenterRecent(string Id, string Title, int Count, bool FromPhone, bool Open);

/// <summary>A display the show can go on.</summary>
/// <param name="Name">As the system names it.</param>
/// <param name="Width">Its size in points (what the system calls "looks like"), for telling two of a kind apart; 0 from a computer from before.</param>
public sealed record PresenterDisplay(string Id, string Name, bool BuiltIn, int Width = 0, int Height = 0);

/// <summary>
/// Where the show goes: full screen or in a window, the displays the slides play on and the presenter window's. A
/// computer from before there could be several sends only <see cref="Display"/>, and a phone from before reads only it.
/// </summary>
/// <param name="Display">The main display picked for the slides, by id; empty for automatic.</param>
/// <param name="Slides">Every display picked for the slides, by id, the main one first; empty for automatic. Null from a computer from before.</param>
/// <param name="Presenter">The presenter window's display, by id; empty for automatic, <see cref="PresenterScreenChoices.None"/> for none.</param>
/// <param name="Showing">Where the slides are (or would go) now, Automatic worked out, by id; the main one first.</param>
/// <param name="PresenterShowing">Where the presenter window is (or would go) now, by id; null for none.</param>
/// <param name="Invite">The audience view's invite screen is up; null where the computer has none (or is from before).</param>
public sealed record PresenterScreenView(
    bool FullScreen,
    string Display,
    IReadOnlyList<PresenterDisplay> Displays,
    IReadOnlyList<string>? Slides = null,
    string? Presenter = null,
    IReadOnlyList<string>? Showing = null,
    string? PresenterShowing = null,
    bool? Invite = null);

/// <summary>The presenter window's choices besides a display.</summary>
public static class PresenterScreenChoices
{
    /// <summary>Where Notcho picks: the built-in display, or another one not showing slides.</summary>
    public const string Automatic = "";

    /// <summary>No presenter window.</summary>
    public const string None = "none";
}

/// <summary>What became of one upload, by its tus id (the last part of its address).</summary>
/// <param name="State">One of <see cref="PresenterUploadStates"/>.</param>
/// <param name="Reason">Why it was refused: one of <see cref="PresenterReasons"/>.</param>
public sealed record PresenterUploadView(string Id, string State, string? Reason = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(PresenterStage))]
[JsonSerializable(typeof(PresenterRecents))]
[JsonSerializable(typeof(PresenterScreenView))]
[JsonSerializable(typeof(PresenterUploadView))]
[JsonSerializable(typeof(PresenterCommand))]
public sealed partial class PresenterJson : JsonSerializerContext;

/// <summary>Where the presenter module lives.</summary>
public static class PresenterRoutes
{
    /// <summary>The presenter module's id (the Presentation chip's), and its hub's name: the Prompter page's second module.</summary>
    public const string Module = "presenter";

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
    Display,
    /// <summary>A display added to the slides' displays (<c>On</c>) or taken off them; an empty display is automatic again.</summary>
    Slides,
    /// <summary>The presenter window's display: a display's id, or one of <see cref="PresenterScreenChoices"/>.</summary>
    Presenter,
    /// <summary>The audience view's invite screen up (<c>On</c>, turning the audience view on first) or away.</summary>
    Invite
}

/// <summary>One command from a phone.</summary>
/// <param name="Slide">The deck index, for <see cref="PresenterAction.GoTo"/> (kept to the deck).</param>
/// <param name="Recent">A recent deck's id, for <see cref="PresenterAction.OpenRecent"/>: its card, not the show.</param>
/// <param name="Display">A display's id (empty for automatic), for <see cref="PresenterAction.Display"/> and
/// <see cref="PresenterAction.Slides"/>; or <see cref="PresenterScreenChoices.None"/> too, for <see cref="PresenterAction.Presenter"/>.</param>
/// <param name="On">Full screen or not, for <see cref="PresenterAction.FullScreen"/>; on the slides or off, for <see cref="PresenterAction.Slides"/>.</param>
public sealed record PresenterCommand(PresenterAction Action, int Slide = 0, string? Recent = null, bool On = false, string? Display = null)
{
    /// <summary>The longest display id taken: the computer's are a few dozen characters.</summary>
    const int MaxDisplay = 200;

    /// <summary>
    /// The command checked for shape (what it names is checked against the computer's state): null for an action the
    /// computer doesn't know, or one missing what it needs. What comes off the wire is whatever the phone sent.
    /// </summary>
    public PresenterCommand? Checked() => this.Action switch
    {
        PresenterAction.GoTo => this.Slide >= 0 ? new(this.Action, Slide: this.Slide) : null,
        PresenterAction.OpenRecent => this.Recent is { } recent && PresenterFiles.IsId(recent) ? new(this.Action, Recent: recent) : null,
        PresenterAction.FullScreen or PresenterAction.Invite => new(this.Action, On: this.On),
        PresenterAction.Display or PresenterAction.Presenter => this.Display is { Length: <= MaxDisplay } display ? new(this.Action, Display: display) : null,
        PresenterAction.Slides => this.Display is { Length: <= MaxDisplay } display ? new(this.Action, Display: display, On: this.On) : null,
        _ when Enum.IsDefined(this.Action) => new(this.Action),
        _ => null
    };
}
