using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Views;
using Shiny.Controls.Office.Packaging;
using Shiny.Controls.Office.Presentation;
using Shiny.Controls.Office.Skia;

namespace Notcho.Services;

/// <summary>
/// A deck opened and checked, ready to show: its model, its pictures, what the renderer said it can't draw, and the
/// fonts its text is set in that this computer doesn't have (<see cref="DeckFonts"/>).
/// </summary>
public sealed record LoadedDeck(string Path, string Title, string DeckId, SlideDeck Deck, IReadOnlyList<string> Unsupported, SlideThumbnails Thumbnails, byte[]? First)
{
    public IReadOnlyList<string> MissingFonts { get; init; } = [];

    public int Count => this.Deck.Slides.Count;
}

/// <summary>
/// Notcho presents a .pptx itself: the open deck (dropped on the notch, opened from the Presentation tab, or one of the
/// recent five), the one <see cref="SlideShowSession"/> while a show runs, and its windows (through the head's
/// <see cref="IShowWindows"/>). The Deck's slide keys drive it through <see cref="ISlideShows"/>; the phone's Slides mode
/// reads and drives it through <see cref="PresenterModule"/>, and may load decks onto it (a recent one, or one uploaded
/// from the phone, kept in <see cref="UploadFolder"/> only while it's recent).
/// </summary>
/// <remarks>
/// <para>Opening isn't starting: a deck dropped on the notch, or loaded from a phone, shows its card, and Start is a separate press.</para>
/// <para>State changes on the main thread; commands from any thread are handed to it.</para>
/// <para>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</para>
/// </remarks>
[Singleton(AsSelf = true)]
sealed class PresenterShowService : ISlideShows
{
    /// <summary>A deck that takes longer than this to read is given up on.</summary>
    static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Where decks uploaded from phones are kept while they're recent: Notcho's own folder, never the user's.</summary>
    public static readonly string DefaultUploadFolder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Presenter", "Uploads");

    readonly IDispatcher dispatcher;
    readonly DesktopSettings settings;
    readonly IFileDialogs dialogs;
    readonly IShowWindows? windows;
    readonly ILogger<PresenterShowService> logger;
    readonly PresenterShowServiceLocalized l;
    readonly PresenterPageLocalized pageStrings;
    /// <summary>The audience view's room: what it puts over the slides, and the first say on Esc while it does.</summary>
    readonly AudienceRoom? audience;
    /// <summary>
    /// For the poll editor, looked up as a show starts (a new poll from the presenter window): the editor takes the audience
    /// service, which takes this one.
    /// </summary>
    readonly IServiceProvider? services;
    SlideShowWindows? shown;
    IDisposable? keys;
    PresenterShow? current;
    /// <summary>The deck indexes the running show plays, as of its last change.</summary>
    IReadOnlyList<int> currentOrder = [];
    /// <summary>When <see cref="current"/> was taken (<see cref="Environment.TickCount64"/>), so its timer can be run on.</summary>
    long currentAt;
    /// <summary>Recent decks' slide counts and first slides for the phone, by path and when the file was written.</summary>
    readonly Dictionary<(string Path, long Written), RecentPreview> previews = [];
    /// <summary>One recent deck read at a time: a phone opening the Decks sheet asks for all five at once.</summary>
    readonly SemaphoreSlim previewGate = new(1, 1);
    static int fontsRegistered;

    public PresenterShowService(IDispatcher dispatcher, DesktopSettings settings, IFileDialogs dialogs, ILogger<PresenterShowService> logger,
        Notcho.Services.PresenterShowServiceLocalized l, Notcho.Views.PresenterPageLocalized pageStrings, IShowWindows? windows = null,
        AudienceRoom? audience = null, IServiceProvider? services = null)
    {
        this.audience = audience;
        this.services = services;
        this.dispatcher = dispatcher;
        this.settings = settings;
        this.dialogs = dialogs;
        this.logger = logger;
        this.l = l;
        this.pageStrings = pageStrings;
        this.windows = windows;
        if (windows != null)
            windows.DisplaysChanged += (_, _) => this.OnDisplaysChanged();
    }

    /// <summary>This head can show a slide show (macOS for now); without it the Presentation tab has no deck card.</summary>
    public bool CanPresent => this.windows != null;

    /// <summary>The deck open now, or null.</summary>
    public LoadedDeck? Loaded { get; private set; }

    /// <summary>The file being opened, by name, while it's checked and read.</summary>
    public string? Opening { get; private set; }

    /// <summary>Why the last deck wasn't opened or started, until the next try.</summary>
    public string? Problem { get; private set; }

    /// <summary><see cref="Problem"/> as one of the phone's <see cref="Notcho.Deck.PresenterReasons"/>, for it to say in its own language.</summary>
    public string? ProblemCode { get; private set; }

    /// <summary>Where decks uploaded from phones land (the tests' own folder in tests).</summary>
    public string UploadFolder { get; internal set; } = DefaultUploadFolder;

    /// <summary>The running show, or null.</summary>
    public SlideShowSession? Session { get; private set; }

    /// <summary>The recent decks still on disk, newest first.</summary>
    public IReadOnlyList<string> Recents => RecentDecks.Existing(this.settings.SlideShowRecents, File.Exists);

    /// <summary>The displays the show can go on; empty without <see cref="CanPresent"/>.</summary>
    public IReadOnlyList<ShowDisplay> Displays => this.windows?.Displays ?? [];

    /// <summary>
    /// Where the show goes: the displays the slides play on and the presenter window's display, each automatic until
    /// chosen. Changed during a show, its windows move, come or go at once, on the same slide. The notch's Screens rows,
    /// Settings ▸ Deck and the phone's are this one.
    /// </summary>
    public ShowScreens Screens
    {
        get => this.settings.SlideShowScreens;
        set
        {
            if (value.SameAs(this.settings.SlideShowScreens))
                return;
            this.settings.SlideShowScreens = value;
            this.shown?.Place(value);
            this.RaiseDeckChanged();
            this.RaiseChanged();
        }
    }

    /// <summary>
    /// Where the windows go on the displays connected now (Automatic worked out), or null without a display: during a show
    /// where they are, in a window too (the main display is where it opened).
    /// </summary>
    public ShowLayout? Layout => this.Displays is { Count: > 0 } displays ? ShowPlacement.Place(displays, this.Screens) : null;

    /// <summary>The main display the slides go on by id, empty for automatic: one display alone (a phone from before there could be several).</summary>
    public string DisplayId
    {
        get => this.Screens.Slides.FirstOrDefault() ?? "";
        set => this.Screens = this.Screens.WithSlides(value);
    }

    /// <summary>A display added to the slides' displays, or taken off them; all taken off, Notcho picks again.</summary>
    public void ToggleSlides(string displayId) => this.Screens = this.Screens.ToggleSlides(displayId);

    /// <summary>The slides back on the display Notcho picks.</summary>
    public void SlidesAutomatic() => this.Screens = this.Screens with { Slides = [] };

    /// <summary>The presenter window's display: empty for automatic, <see cref="ShowScreens.NoPresenter"/> for none, or a display's id.</summary>
    public void PresenterOn(string presenter) => this.Screens = this.Screens.WithPresenter(presenter);

    /// <summary>
    /// Start presents full screen (on) or in a window (off). Changed during a show, the slides move between the two. The
    /// deck card's switch and the phone's are this one.
    /// </summary>
    public bool FullScreen
    {
        get => this.settings.SlideShowFullScreen;
        set
        {
            if (value == this.settings.SlideShowFullScreen)
                return;
            this.settings.SlideShowFullScreen = value;
            this.shown?.SetWindowed(!value);
            this.RaiseDeckChanged();
            this.RaiseChanged();
        }
    }

    /// <summary>Paired phones get the notes and the slides' pictures.</summary>
    public bool NotesOnPhones
    {
        get => this.settings.PresenterNotesOnPhones;
        set
        {
            this.settings.PresenterNotesOnPhones = value;
            this.RaiseChanged();
        }
    }

    /// <summary>Paired phones may upload decks. Turned off, every deck a phone uploaded is deleted.</summary>
    public bool UploadsFromPhones
    {
        get => this.settings.PresenterPhoneUploads;
        set
        {
            this.settings.PresenterPhoneUploads = value;
            if (!value)
                this.DeletePhoneDecks();
            this.RaiseChanged();
        }
    }

    /// <summary>
    /// Has the first say on a key in the show's windows (the invite screen, put away by Esc while it's up): true when it
    /// used the key, which then doesn't reach the show.
    /// </summary>
    public Func<string, bool>? KeyFirst { get; set; }

    /// <summary>A deck opened or closed, a show started or ended, the recents or displays changed: the tab's card is built again.</summary>
    public event EventHandler? DeckChanged;

    /// <summary>A recent deck's slide count became known (read for a phone's Decks sheet). Any thread.</summary>
    public event EventHandler? RecentsChanged;

    /// <summary>A phone loaded a deck: the notch opens to its card.</summary>
    public event EventHandler? OpenedFromPhone;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    /// <remarks>The show as of its last change: <see cref="PresenterShow.Elapsed"/> runs on from there unless it's paused.</remarks>
    public PresenterShow? Current => this.current;

    /// <inheritdoc />
    public ShowDisplay? Screen => this.current == null ? null : this.shown?.Screen;

    public OpenDeck? Open => this.Loaded is { } deck ? new OpenDeck(deck.DeckId, deck.Title, deck.Count) : null;

    /// <summary>The system's Open dialog for a .pptx or .ppsx, then <see cref="OpenAsync"/>.</summary>
    public async Task PickAsync()
    {
        var path = await this.dialogs.PickFileAsync(this.l.OpenDialogTitle, DeckChecks.Extensions);
        if (path != null)
            await this.OpenAsync(path);
    }

    /// <summary>
    /// Checks the file (macros, ZIP bombs, damage) and reads it off the main thread, then shows its card. Refused while a
    /// show runs; a refusal or failure leaves the deck that was open as it was, and says why.
    /// </summary>
    public async Task<bool> OpenAsync(string path)
    {
        if (!this.CanPresent)
            return false;
        if (this.Session != null)
        {
            this.Fail(this.l.EndShowFirst, PresenterReasons.ShowRunning);
            return false;
        }

        // A phone's deck is named by a GUID on disk: the card says it came from the phone instead.
        this.Opening = this.RecentTitle(path);
        this.Problem = null;
        this.ProblemCode = null;
        this.RaiseDeckChanged();
        try
        {
            var (refusal, loaded) = await Task.Run(() => Load(path)).WaitAsync(OpenTimeout);
            if (loaded == null)
            {
                if (refusal == DeckRefusal.Missing)
                    this.SetRecents(RecentDecks.Remove(this.settings.SlideShowRecents, path));
                this.Fail(this.Refused(refusal), Code(refusal));
                return false;
            }
            this.Loaded?.Thumbnails.Dispose();
            this.Loaded = loaded with { Title = this.RecentTitle(path) };
            this.SetRecents(RecentDecks.Add(this.settings.SlideShowRecents, path));
            this.Opening = null;
            this.RaiseDeckChanged();
            this.RaiseChanged();
            return true;
        }
        catch (TimeoutException)
        {
            this.Fail(this.l.RefusedTimeout, PresenterReasons.Timeout);
        }
        catch (Exception ex)
        {
            // A deck that makes the renderer throw: nothing opened, and the deck that was open stays.
            this.logger.LogWarning(ex, "A deck couldn't be read");
            this.Fail(this.l.RefusedDamaged, PresenterReasons.Damaged);
        }
        return false;
    }

    /// <summary>
    /// A deck a phone uploaded, already in <see cref="UploadFolder"/>: opened as Open deck… opens one, and the notch opens
    /// to its card. Refused (or uploads turned off meanwhile), the file is deleted. Null when it opened, else why not (one
    /// of <see cref="PresenterReasons"/>). On the main thread.
    /// </summary>
    public async Task<string?> OpenFromPhoneAsync(string path)
    {
        string? reason;
        if (!this.UploadsFromPhones)
            reason = PresenterReasons.UploadsOff;
        else if (await this.OpenAsync(path))
            reason = null;
        else
            reason = this.ProblemCode ?? PresenterReasons.Damaged;

        if (reason == null)
            this.OpenedFromPhone?.Invoke(this, EventArgs.Empty);
        else
            DeleteQuietly(path);
        return reason;
    }

    /// <summary>A recent deck opened from a phone: as from the tab, and the notch opens to its card.</summary>
    public async Task OpenRecentFromPhoneAsync(string path)
    {
        if (await this.OpenAsync(path))
            this.OpenedFromPhone?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes a recent deck off the list. The file stays where it is, unless it came from a phone.</summary>
    public void Forget(string path)
    {
        this.SetRecents(RecentDecks.Remove(this.settings.SlideShowRecents, path));
        this.RaiseDeckChanged();
    }

    /// <summary>Uploaded by a phone: in <see cref="UploadFolder"/>, where nothing else is ever kept.</summary>
    public bool IsFromPhone(string path)
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        return String.Equals(folder?.TrimEnd(System.IO.Path.DirectorySeparatorChar), System.IO.Path.GetFullPath(this.UploadFolder).TrimEnd(System.IO.Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Every deck a phone uploaded, off the recents and deleted (uploads turned off, or Delete phone decks). The open
    /// one is closed first; during a show it stays until it leaves the recents.
    /// </summary>
    public void DeletePhoneDecks()
    {
        if (this.Session == null && this.Loaded is { } loaded && this.IsFromPhone(loaded.Path))
            this.Close();
        var keep = this.Session != null ? this.Loaded?.Path : null;
        this.SetRecents(this.settings.SlideShowRecents.Where(p => !this.IsFromPhone(p) || String.Equals(p, keep, StringComparison.OrdinalIgnoreCase)).ToArray());
        this.PrunePhoneDecks();
        this.RaiseDeckChanged();
    }

    /// <summary>Whether a phone has uploaded a deck that's still kept.</summary>
    public bool HasPhoneDecks => this.settings.SlideShowRecents.Any(this.IsFromPhone);

    /// <summary>
    /// Files in <see cref="UploadFolder"/> that aren't a recent deck any more (left by a Notcho that quit mid-way, say),
    /// deleted. Its unfinished uploads (<c>.partial</c>) are the Deck server's.
    /// </summary>
    public void PrunePhoneDecks()
    {
        if (!Directory.Exists(this.UploadFolder))
            return;
        var keep = this.settings.SlideShowRecents.Append(this.Loaded?.Path ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(this.UploadFolder).Where(f => !keep.Contains(f)))
            DeleteQuietly(file);
    }

    /// <summary>The recents set, and the phone decks that just left them deleted: they're kept only while they're recent.</summary>
    void SetRecents(string[] next)
    {
        var gone = this.settings.SlideShowRecents.Where(p => !next.Contains(p, StringComparer.OrdinalIgnoreCase)).Where(this.IsFromPhone).ToList();
        this.settings.SlideShowRecents = next;
        foreach (var path in gone.Where(p => !String.Equals(p, this.Loaded?.Path, StringComparison.OrdinalIgnoreCase)))
            DeleteQuietly(path);
    }

    static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruned at the next start.
        }
    }

    /// <summary>A recent deck's name: its file's, or From phone for one a phone uploaded (named by a GUID on disk).</summary>
    public string RecentTitle(string path) => this.IsFromPhone(path) ? this.l.FromPhone : System.IO.Path.GetFileNameWithoutExtension(path);

    /// <summary>A recent deck's id for a phone: a hash of its path, so the phone never sees the path.</summary>
    public static string RecentId(string path)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }

    /// <summary>A recent deck's slide count, when it's known (it's open, or a phone has had its picture); else 0.</summary>
    public int KnownCount(string path)
    {
        if (this.Loaded is { } deck && String.Equals(deck.Path, path, StringComparison.OrdinalIgnoreCase))
            return deck.Count;
        lock (this.previews)
            return this.previews.TryGetValue((path, Written(path)), out var preview) ? preview.Count : 0;
    }

    /// <summary>
    /// A recent deck's first slide at 160 points, for a phone's Decks sheet: read with the same checks as opening it, one
    /// deck at a time, and kept for the session (by path and when it was written). Null for a deck that won't open.
    /// </summary>
    public async Task<byte[]?> RecentPictureAsync(string path, CancellationToken ct = default)
    {
        if (this.Loaded is { } deck && String.Equals(deck.Path, path, StringComparison.OrdinalIgnoreCase))
            return await deck.Thumbnails.GetAsync(FirstShown(deck.Deck), 160, ThumbnailFormat.Webp, ct);

        var key = (path, Written(path));
        lock (this.previews)
        {
            if (this.previews.TryGetValue(key, out var known))
                return known.Picture;
        }
        await this.previewGate.WaitAsync(ct);
        RecentPreview preview;
        try
        {
            lock (this.previews)
            {
                if (this.previews.TryGetValue(key, out var known))
                    return known.Picture;
            }
            preview = await Task.Run(() => Preview(path), ct).WaitAsync(OpenTimeout, ct);
            lock (this.previews)
                this.previews[key] = preview;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogDebug(ex, "A recent deck's picture couldn't be made");
            preview = new RecentPreview(0, null);
            lock (this.previews)
                this.previews[key] = preview;
        }
        finally
        {
            this.previewGate.Release();
        }
        if (preview.Count > 0)
            this.RecentsChanged?.Invoke(this, EventArgs.Empty);
        return preview.Picture;
    }

    /// <summary>
    /// The deck's notes for the teleprompter, read as the show reads the deck (the same checks, nothing rendered), slides
    /// the show skips left out. Null for a file the show wouldn't open.
    /// </summary>
    public async Task<IReadOnlyList<SlideNotes>?> ReadNotesAsync(string path)
    {
        if (DeckChecks.Check(path) != DeckRefusal.None)
            return null;
        try
        {
            using var cancel = new CancellationTokenSource(OpenTimeout);
            var deck = await Task.Run(() => SlideDeck.OpenAsync(path, null, editable: false, cancel.Token)).ConfigureAwait(false);
            return deck.Slides
                .Where(slide => !slide.IsHidden)
                .Select(slide => new SlideNotes(NullIfBlank(slide.Title), NullIfBlank(slide.Notes)))
                .ToList();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read a deck's notes for the teleprompter");
            return null;
        }
    }

    static string? NullIfBlank(string? text) => String.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The checks, then the renderer, for a recent deck's count and first slide; nothing kept but those.</summary>
    static async Task<RecentPreview> Preview(string path)
    {
        if (DeckChecks.Check(path) != DeckRefusal.None)
            return new RecentPreview(0, null);
        RegisterFonts();
        using var cancel = new CancellationTokenSource(OpenTimeout);
        var deck = await SlideDeck.OpenAsync(path, null, editable: false, cancel.Token).ConfigureAwait(false);
        if (deck.Slides.Count == 0)
            return new RecentPreview(0, null);
        return new RecentPreview(deck.Slides.Count, SlideThumbnails.Render(deck, FirstShown(deck), 160, ThumbnailFormat.Webp));
    }

    static long Written(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;

    sealed record RecentPreview(int Count, byte[]? Picture);

    /// <summary>The running show now (its timer run on since its last change), with the slides it plays; null without one.</summary>
    public (PresenterShow Show, IReadOnlyList<int> Order)? ShowNow()
    {
        if (this.current is not { } show)
            return null;
        var since = TimeSpan.FromMilliseconds(Environment.TickCount64 - this.currentAt);
        return (show.TimerPaused ? show : show with { Elapsed = show.Elapsed + since, SlideElapsed = show.SlideElapsed + since }, this.currentOrder);
    }

    /// <summary>Closes the open deck and lets its pictures go. Not during a show.</summary>
    public void Close()
    {
        if (this.Session != null || this.Loaded == null)
            return;
        this.Loaded.Thumbnails.Dispose();
        this.Loaded = null;
        this.Problem = null;
        this.ProblemCode = null;
        this.RaiseDeckChanged();
        this.RaiseChanged();
    }

    /// <summary>A picture of a slide of the open deck, rendered offscreen the first time; null without a deck or past its end.</summary>
    public Task<byte[]?> ThumbnailAsync(int slide, int width, ThumbnailFormat format = ThumbnailFormat.Png)
        => this.Loaded is { } deck ? deck.Thumbnails.GetAsync(slide, width, format) : Task.FromResult<byte[]?>(null);

    /// <summary>For presentation mode: the open deck, or the most recent one opened first. Null when it started, or why not.</summary>
    public async Task<string?> StartForPresentationAsync()
    {
        if (this.Session != null)
            return null;
        if (this.Loaded == null)
        {
            var recent = this.Recents.FirstOrDefault();
            if (recent == null)
                return this.l.NoDeck;
            if (!await this.OpenAsync(recent))
                return this.Problem ?? this.l.NoDeck;
        }
        this.Start();
        return this.Session != null ? null : this.Problem ?? this.l.NoDeck;
    }

    public void Start(int? slide = null, bool? windowed = null) => this.OnMain(() =>
    {
        if (this.Session != null || this.windows == null)
            return;
        if (this.Loaded is not { } deck)
        {
            this.Fail(this.l.NoDeck, PresenterReasons.NoDeck);
            return;
        }
        if (this.windows.Displays.Count == 0)
            return;

        var first = slide is { } s && s >= 0 && s < deck.Count ? s : FirstShown(deck.Deck);
        var session = new SlideShowSession(deck.Deck, deck.DeckId, deck.Title, first);
        session.Changed += (_, _) => this.OnShowChanged(session);
        session.Ended += (_, _) => this.Finish(session);
        this.Session = session;
        this.Problem = null;
        this.ProblemCode = null;
        this.Capture(session);
        try
        {
            this.shown = new SlideShowWindows(session, deck.Thumbnails, this.windows, this.dispatcher, this.pageStrings, this.Screens, windowed ?? !this.FullScreen,
                this.audience, this.services?.GetService<PollEditor>() is { } polls ? polls.NewInPanel : null);
            this.shown.Open();
            // Esc takes away what the audience view put over the slides first; only the next one ends the show.
            this.keys = this.windows.BeginShow(key => this.KeyFirst?.Invoke(key) == true || this.audience?.DismissOnKey(key) == true || session.Key(key));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The slide show's windows couldn't open");
            session.End();
            return;
        }
        this.RaiseDeckChanged();
        this.RaiseChanged();
    });

    public void End() => this.OnMain(() => this.Session?.End());

    public void Next() => this.OnMain(() => this.Session?.Next());

    public void Previous() => this.OnMain(() => this.Session?.Previous());

    public void GoTo(int slide) => this.OnMain(() => this.Session?.GoTo(slide));

    public void SetScreen(ShowScreen screen) => this.OnMain(() => this.Session?.SetScreen(screen));

    public void PauseTimer(bool paused) => this.OnMain(() => this.Session?.PauseTimer(paused));

    public void ResetTimer() => this.OnMain(() => this.Session?.ResetTimer());

    /// <summary>The first slide the show plays: the first that isn't hidden.</summary>
    static int FirstShown(SlideDeck deck)
    {
        var shown = deck.Slides.Select((s, i) => (s, i)).FirstOrDefault(x => !x.s.IsHidden);
        return shown.s == null ? 0 : shown.i;
    }

    void OnShowChanged(SlideShowSession session)
    {
        if (session != this.Session)
            return;
        this.Capture(session);
        this.RaiseChanged();
    }

    /// <summary>The show as it is now, for whoever reads it off the main thread (the phone, the keys).</summary>
    void Capture(SlideShowSession session)
    {
        this.currentOrder = session.Controller.Order.ToList();
        this.currentAt = Environment.TickCount64;
        this.current = session.State();
    }

    /// <summary>The show is over (Esc, End, past the end screen, a window closed): every window put away.</summary>
    void Finish(SlideShowSession session)
    {
        if (session != this.Session)
            return;
        this.keys?.Dispose();
        this.keys = null;
        this.shown?.Close();
        this.shown = null;
        // The next show starts on its slides, not on whatever the audience view had over this one's.
        this.audience?.Hide();
        this.Session = null;
        this.current = null;
        this.currentOrder = [];
        this.RaiseDeckChanged();
        this.RaiseChanged();
    }

    /// <summary>A display came or went: the show's windows go where they now can, and the tab's (and phone's) display list follows.</summary>
    void OnDisplaysChanged()
    {
        this.shown?.Place(this.Screens);
        this.RaiseDeckChanged();
        this.RaiseChanged();
    }

    /// <summary>The checks, then the renderer, off the main thread.</summary>
    static async Task<(DeckRefusal Refusal, LoadedDeck? Deck)> Load(string path)
    {
        var refusal = DeckChecks.Check(path);
        if (refusal != DeckRefusal.None)
            return (refusal, null);
        RegisterFonts();

        var unsupported = new UnsupportedFeatureCollector();
        using var cancel = new CancellationTokenSource(OpenTimeout);
        var deck = await SlideDeck.OpenAsync(path, unsupported, editable: false, cancel.Token).ConfigureAwait(false);
        if (deck.Slides.Count == 0)
            return (DeckRefusal.Damaged, null);

        var thumbnails = new SlideThumbnails(deck);
        var first = await thumbnails.GetAsync(FirstShown(deck), 480).ConfigureAwait(false);
        var features = unsupported.Features.Select(f => f.Feature).Distinct().ToList();
        var title = System.IO.Path.GetFileNameWithoutExtension(path);
        return (DeckRefusal.None, new LoadedDeck(path, title, DeckId(path), deck, features, thumbnails, first)
        {
            MissingFonts = DeckFonts.Missing(deck)
        });
    }

    /// <summary>A hash of the path and the time it was written, so a deck edited since gets new pictures.</summary>
    public static string DeckId(string path)
    {
        var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{path}|{written}"));
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }

    /// <summary>
    /// Carlito, metric-compatible with Calibri (PowerPoint's old default), from the fonts the head ships beside the app,
    /// so a Calibri deck keeps its line breaks on a Mac without Office. Once, on the first deck.
    /// </summary>
    static void RegisterFonts()
    {
        if (Interlocked.Exchange(ref fontsRegistered, 1) == 1)
            return;
        var folder = System.IO.Path.Combine(AppContext.BaseDirectory, "Fonts");
        if (!Directory.Exists(folder))
            return;
        // The renderer already tries Carlito for Calibri when Calibri isn't installed; registered, it's always there.
        foreach (var file in Directory.EnumerateFiles(folder, "*.ttf"))
            OfficeFontRegistry.Default.Register(File.ReadAllBytes(file));
    }

    string Refused(DeckRefusal refusal) => refusal switch
    {
        DeckRefusal.Missing => this.l.RefusedMissing,
        DeckRefusal.NotADeck => this.l.RefusedNotADeck,
        DeckRefusal.Macros => this.l.RefusedMacros,
        DeckRefusal.TooBig => this.l.RefusedTooBig,
        DeckRefusal.ZipBomb => this.l.RefusedZipBomb,
        _ => this.l.RefusedDamaged
    };

    static string Code(DeckRefusal refusal) => refusal switch
    {
        DeckRefusal.Missing => PresenterReasons.Missing,
        DeckRefusal.NotADeck => PresenterReasons.NotADeck,
        DeckRefusal.Macros => PresenterReasons.Macros,
        DeckRefusal.TooBig => PresenterReasons.TooBig,
        DeckRefusal.ZipBomb => PresenterReasons.ZipBomb,
        _ => PresenterReasons.Damaged
    };

    void Fail(string problem, string code)
    {
        this.Opening = null;
        this.Problem = problem;
        this.ProblemCode = code;
        this.RaiseDeckChanged();
        // The phone says why too.
        this.RaiseChanged();
    }

    void OnMain(Action action)
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(action);
        else
            action();
    }

    void RaiseDeckChanged() => this.DeckChanged?.Invoke(this, EventArgs.Empty);

    void RaiseChanged() => this.Changed?.Invoke(this, EventArgs.Empty);
}
