using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;
using Shiny.Controls.Office.Packaging;
using Shiny.Controls.Office.Presentation;
using Shiny.Controls.Office.Skia;

namespace Notcho.Services;

/// <summary>A deck opened and checked, ready to show: its model, its pictures, and what the renderer said it can't draw.</summary>
public sealed record LoadedDeck(string Path, string Title, string DeckId, SlideDeck Deck, IReadOnlyList<string> Unsupported, SlideThumbnails Thumbnails, byte[]? First)
{
    public int Count => this.Deck.Slides.Count;
}

/// <summary>
/// Notcho presents a .pptx itself: the open deck (dropped on the notch, opened from the Presentation tab, or one of the
/// recent five), the one <see cref="SlideShowSession"/> while a show runs, and its windows (through the head's
/// <see cref="IShowWindows"/>). The Deck's slide keys drive it through <see cref="ISlideShows"/>; the phone (step 7) will
/// read <see cref="Current"/>, <see cref="Changed"/> and <see cref="ThumbnailAsync"/>.
/// </summary>
/// <remarks>
/// <para>Opening isn't starting: a deck dropped on the notch shows its card, and Start is a separate press.</para>
/// <para>State changes on the main thread; commands from any thread are handed to it.</para>
/// <para>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</para>
/// </remarks>
[Singleton(AsSelf = true)]
sealed class PresenterShowService : ISlideShows
{
    /// <summary>A deck that takes longer than this to read is given up on.</summary>
    static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(60);

    readonly IDispatcher dispatcher;
    readonly DesktopSettings settings;
    readonly IFileDialogs dialogs;
    readonly IShowWindows? windows;
    readonly ILogger<PresenterShowService> logger;
    readonly PresenterShowServiceLocalized l;
    readonly PresenterPageLocalized pageStrings;
    SlideShowWindows? shown;
    IDisposable? keys;
    PresenterShow? current;
    static int fontsRegistered;

    public PresenterShowService(IDispatcher dispatcher, DesktopSettings settings, IFileDialogs dialogs, ILogger<PresenterShowService> logger,
        Notcho.Services.PresenterShowServiceLocalized l, Notcho.Views.PresenterPageLocalized pageStrings, IShowWindows? windows = null)
    {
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

    /// <summary>The running show, or null.</summary>
    public SlideShowSession? Session { get; private set; }

    /// <summary>The recent decks still on disk, newest first.</summary>
    public IReadOnlyList<string> Recents => RecentDecks.Existing(this.settings.SlideShowRecents, File.Exists);

    /// <summary>The displays the show can go on; empty without <see cref="CanPresent"/>.</summary>
    public IReadOnlyList<ShowDisplay> Displays => this.windows?.Displays ?? [];

    /// <summary>The display picked for the slides, by id; empty for automatic.</summary>
    public string DisplayId
    {
        get => this.settings.SlideShowDisplay;
        set
        {
            this.settings.SlideShowDisplay = value;
            this.RaiseDeckChanged();
        }
    }

    /// <summary>A deck opened or closed, a show started or ended, the recents or displays changed: the tab's card is built again.</summary>
    public event EventHandler? DeckChanged;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    /// <remarks>The show as of its last change: <see cref="PresenterShow.Elapsed"/> runs on from there unless it's paused.</remarks>
    public PresenterShow? Current => this.current;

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
            this.Fail(this.l.EndShowFirst);
            return false;
        }

        this.Opening = System.IO.Path.GetFileNameWithoutExtension(path);
        this.Problem = null;
        this.RaiseDeckChanged();
        try
        {
            var (refusal, loaded) = await Task.Run(() => Load(path)).WaitAsync(OpenTimeout);
            if (loaded == null)
            {
                if (refusal == DeckRefusal.Missing)
                    this.settings.SlideShowRecents = RecentDecks.Remove(this.settings.SlideShowRecents, path);
                this.Fail(this.Refused(refusal));
                return false;
            }
            this.Loaded?.Thumbnails.Dispose();
            this.Loaded = loaded;
            this.settings.SlideShowRecents = RecentDecks.Add(this.settings.SlideShowRecents, path);
            this.Opening = null;
            this.RaiseDeckChanged();
            this.RaiseChanged();
            return true;
        }
        catch (TimeoutException)
        {
            this.Fail(this.l.RefusedTimeout);
        }
        catch (Exception ex)
        {
            // A deck that makes the renderer throw: nothing opened, and the deck that was open stays.
            this.logger.LogWarning(ex, "A deck couldn't be read");
            this.Fail(this.l.RefusedDamaged);
        }
        return false;
    }

    /// <summary>Takes a recent deck off the list (the file stays where it is).</summary>
    public void Forget(string path)
    {
        this.settings.SlideShowRecents = RecentDecks.Remove(this.settings.SlideShowRecents, path);
        this.RaiseDeckChanged();
    }

    /// <summary>Closes the open deck and lets its pictures go. Not during a show.</summary>
    public void Close()
    {
        if (this.Session != null || this.Loaded == null)
            return;
        this.Loaded.Thumbnails.Dispose();
        this.Loaded = null;
        this.Problem = null;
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

    public void Start(int? slide = null, bool windowed = false) => this.OnMain(() =>
    {
        if (this.Session != null || this.windows == null)
            return;
        if (this.Loaded is not { } deck)
        {
            this.Fail(this.l.NoDeck);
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
        this.current = session.State();
        try
        {
            this.shown = new SlideShowWindows(session, deck.Thumbnails, this.windows, this.dispatcher, this.pageStrings, this.DisplayId, windowed);
            this.shown.Open();
            this.keys = this.windows.BeginShow(session.Key);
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
        this.current = session.State();
        this.RaiseChanged();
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
        this.Session = null;
        this.current = null;
        this.RaiseDeckChanged();
        this.RaiseChanged();
    }

    /// <summary>A display came or went: the show's windows go where they now can, and the tab's display list follows.</summary>
    void OnDisplaysChanged()
    {
        this.shown?.Place(this.DisplayId);
        this.RaiseDeckChanged();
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
        return (DeckRefusal.None, new LoadedDeck(path, title, DeckId(path), deck, features, thumbnails, first));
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

    void Fail(string problem)
    {
        this.Opening = null;
        this.Problem = problem;
        this.RaiseDeckChanged();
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
