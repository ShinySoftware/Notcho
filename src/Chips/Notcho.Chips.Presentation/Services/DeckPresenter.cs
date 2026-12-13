using Notcho.Chips;
using Notcho.Deck;
using Shiny;

namespace Notcho.Services;

// The presenter module's seam: Notcho's slide show as a phone sees it, kept behind an interface so the module can be
// tested with a fake.

/// <summary>Everything a phone shows of the slide show, at one moment.</summary>
/// <param name="Show">The running show, notes and all (the module leaves them out when the switch is off); null when none runs.</param>
/// <param name="Loaded">The open deck, or null.</param>
/// <param name="Problem">Why the last deck wasn't opened or started (<see cref="PresenterReasons"/>), until the next try.</param>
sealed record PresenterState(PresenterShowView? Show, PresenterDeckView? Loaded, string? Problem, IReadOnlyList<PresenterRecent> Recents, PresenterScreenView Screen);

/// <summary>
/// The computer's side of the presenter hub: what a phone is told, and what it may ask. Commands come on the hub's
/// threads, already checked against <see cref="Snapshot"/>; the implementation hands them to the main thread.
/// </summary>
interface IDeckPresenter
{
    /// <summary>The Prompter page's name, for Settings ▸ Deck ▸ Phone pages.</summary>
    string PageName { get; }

    /// <summary>This head can show a slide show at all.</summary>
    bool CanPresent { get; }

    /// <summary>The Presentation tab's Notes on paired phones switch: off, no notes and no pictures.</summary>
    bool NotesOnPhones { get; }

    /// <summary>The Presentation tab's Decks from paired phones switch.</summary>
    bool UploadsFromPhones { get; }

    /// <summary>Where uploaded decks land.</summary>
    string UploadFolder { get; }

    /// <summary>The show, the open deck, the recents and the screen, as they are now. Read on any thread.</summary>
    PresenterState Snapshot();

    /// <summary>A slide of the open deck as WebP (or PNG), at one of the three widths; null when it isn't that deck's.</summary>
    Task<byte[]?> SlidePictureAsync(string deck, int slide, int width, CancellationToken ct);

    /// <summary>A recent deck's first slide, by its id; null for one that isn't recent or won't open.</summary>
    Task<byte[]?> RecentPictureAsync(string recent, CancellationToken ct);

    /// <summary>A phone's command, already checked.</summary>
    void Do(PresenterCommand command);

    /// <summary>A deck a phone uploaded: checked and opened, or refused and deleted. Null when it opened, else why not.</summary>
    Task<string?> OpenUploadAsync(string path);

    /// <summary>Anything a phone shows changed: the show, the deck, the recents, the screen, a switch. Any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>The slide show service and its settings, as the module sees them.</summary>
[Singleton(AsSelf = true)]
sealed class DeckPresenter : IDeckPresenter
{
    readonly PresenterShowService shows;
    readonly IDispatcher dispatcher;
    readonly DeckPresenterLocalized l;

    readonly InviteScreens? invite;

    /// <param name="invite">The audience view's invite screen, for its switch on the phone; null where there's none.</param>
    public DeckPresenter(PresenterShowService shows, IDispatcher dispatcher, Notcho.Services.DeckPresenterLocalized l, InviteScreens? invite = null)
    {
        this.invite = invite;
        if (invite != null)
            invite.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.shows = shows;
        this.dispatcher = dispatcher;
        this.l = l;
        shows.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        // The recents, the problem while opening, the displays: the card's changes the phone shows too.
        shows.DeckChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        shows.RecentsChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string PageName => this.l.PageName;

    public bool CanPresent => this.shows.CanPresent;

    public bool NotesOnPhones => this.shows.NotesOnPhones;

    public bool UploadsFromPhones => this.shows.UploadsFromPhones;

    public string UploadFolder => this.shows.UploadFolder;

    public event EventHandler? Changed;

    public PresenterState Snapshot()
    {
        var loaded = this.shows.Loaded;
        var now = this.shows.ShowNow();
        PresenterShowView? show = now is ({ } s, { } order) ? View(s, order, loaded?.Count ?? 0) : null;
        PresenterDeckView? deck = loaded == null ? null : new PresenterDeckView(loaded.DeckId, loaded.Title, loaded.Count, FirstShown(loaded), this.shows.IsFromPhone(loaded.Path), loaded.Unsupported);
        var recents = this.shows.Recents
            .Select(p => new PresenterRecent(PresenterShowService.RecentId(p), this.shows.RecentTitle(p), this.shows.KnownCount(p), this.shows.IsFromPhone(p), String.Equals(p, loaded?.Path, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return new PresenterState(show, deck, this.shows.ProblemCode, recents, ScreenView(this.shows.FullScreen, this.shows.Displays, this.shows.Screens,
            this.invite is { IsAvailable: true } invite ? invite.IsOn : null));
    }

    /// <summary>
    /// Where the show goes, as a phone shows it: the choices, and where they put the windows now. A display picked once and
    /// unplugged since isn't listed as picked; what's left of the choice is where the show goes (automatic, if nothing is).
    /// </summary>
    internal static PresenterScreenView ScreenView(bool fullScreen, IReadOnlyList<Platform.ShowDisplay> connected, ShowScreens screens, bool? invite = null)
    {
        var displays = connected.Select(d => new PresenterDisplay(d.Id, d.Name, d.IsBuiltIn, (int)Math.Round(d.Frame.Width), (int)Math.Round(d.Frame.Height))).ToList();
        var slides = screens.Slides.Where(id => displays.Any(d => d.Id == id)).ToList();
        var presenter = screens.PresenterNone || displays.Any(d => d.Id == screens.Presenter) ? screens.Presenter : PresenterScreenChoices.Automatic;
        var layout = connected.Count > 0 ? ShowPlacement.Place(connected, screens) : null;
        return new PresenterScreenView(fullScreen, slides.FirstOrDefault() ?? "", displays, slides, presenter,
            layout?.Slides.Select(d => d.Id).ToList() ?? [], layout?.Presenter?.Id, invite);
    }

    static PresenterShowView View(PresenterShow show, IReadOnlyList<int> order, int total) => new(
        show.DeckId,
        show.Title,
        show.Slide,
        show.Position,
        show.Count,
        total,
        show.Click,
        show.Screen switch { ShowScreen.Black => PresenterScreens.Black, ShowScreen.White => PresenterScreens.White, _ => PresenterScreens.Slide },
        show.Notes,
        show.SlideTitle,
        show.Previous,
        show.Next,
        show.NextTitle,
        order,
        (long)show.Elapsed.TotalMilliseconds,
        show.TimerPaused,
        show.AtEnd,
        (long)show.SlideElapsed.TotalMilliseconds);

    static int FirstShown(LoadedDeck deck)
    {
        var first = deck.Deck.Slides.Select((s, i) => (s, i)).FirstOrDefault(x => !x.s.IsHidden);
        return first.s == null ? 0 : first.i;
    }

    public Task<byte[]?> SlidePictureAsync(string deck, int slide, int width, CancellationToken ct)
        => this.shows.Loaded is { } loaded && loaded.DeckId == deck
            ? loaded.Thumbnails.GetAsync(slide, width, ThumbnailFormat.Webp, ct)
            : Task.FromResult<byte[]?>(null);

    public Task<byte[]?> RecentPictureAsync(string recent, CancellationToken ct)
        => this.RecentPath(recent) is { } path ? this.shows.RecentPictureAsync(path, ct) : Task.FromResult<byte[]?>(null);

    string? RecentPath(string id) => this.shows.Recents.FirstOrDefault(p => PresenterShowService.RecentId(p) == id);

    public Task<string?> OpenUploadAsync(string path)
    {
        // Opening reads the deck off the main thread, but the card and the recents change on it.
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.dispatcher.Dispatch(async () =>
        {
            try
            {
                done.TrySetResult(await this.shows.OpenFromPhoneAsync(path));
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }

    public void Do(PresenterCommand command) => this.dispatcher.Dispatch(() => this.Run(command));

    void Run(PresenterCommand command)
    {
        switch (command.Action)
        {
            case PresenterAction.Next:
                this.shows.Next();
                break;
            case PresenterAction.Previous:
                this.shows.Previous();
                break;
            case PresenterAction.GoTo:
                this.shows.GoTo(command.Slide);
                break;
            case PresenterAction.Black:
                this.shows.SetScreen(ShowScreen.Black);
                break;
            case PresenterAction.White:
                this.shows.SetScreen(ShowScreen.White);
                break;
            case PresenterAction.Normal:
                this.shows.SetScreen(ShowScreen.Slide);
                break;
            case PresenterAction.Start:
                this.shows.Start();
                break;
            case PresenterAction.End:
                this.shows.End();
                break;
            case PresenterAction.Pause:
                this.shows.PauseTimer(true);
                break;
            case PresenterAction.Resume:
                this.shows.PauseTimer(false);
                break;
            case PresenterAction.Reset:
                this.shows.ResetTimer();
                break;
            case PresenterAction.OpenRecent when this.RecentPath(command.Recent ?? "") is { } path:
                _ = this.shows.OpenRecentFromPhoneAsync(path);
                break;
            case PresenterAction.Close:
                this.shows.Close();
                break;
            case PresenterAction.FullScreen:
                this.shows.FullScreen = command.On;
                break;
            case PresenterAction.Display:
                this.shows.DisplayId = command.Display ?? "";
                break;
            case PresenterAction.Slides when String.IsNullOrEmpty(command.Display):
                this.shows.SlidesAutomatic();
                break;
            case PresenterAction.Slides:
                this.shows.Screens = this.shows.Screens.WithSlidesOn(command.Display!, command.On);
                break;
            case PresenterAction.Presenter:
                this.shows.PresenterOn(command.Display ?? "");
                break;
            case PresenterAction.Invite when this.invite != null:
                _ = this.invite.SetAsync(command.On);
                break;
        }
    }
}
