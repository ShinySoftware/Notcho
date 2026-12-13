using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A running show's windows: an audience window for each display the slides play on (full screen; or one window to share
/// in a call) and, with a display free for it or in a window, the presenter window, as <see cref="ShowPlacement"/> lays
/// them out from the person's <see cref="ShowScreens"/>. Placed through the head's <see cref="IShowWindows"/> once each
/// has its native window, and placed again when displays come or go or the choice changes: audience windows are made or
/// put away to match, over the same session, so the slide stays where it is.
/// </summary>
/// <remarks>Main thread. Closing any of the windows by hand ends the show.</remarks>
sealed class SlideShowWindows
{
    /// <summary>The audience window's size in a window, before it's resized: 16:9, small enough to sit beside the presenter's.</summary>
    static readonly Size AudienceWindowed = new(960, 540);

    /// <summary>The presenter window beside it.</summary>
    static readonly Size PresenterWindowed = new(1100, 720);

    readonly SlideShowSession session;
    readonly SlideThumbnails thumbnails;
    readonly IShowWindows platform;
    readonly IDispatcher dispatcher;
    readonly PresenterPageLocalized l;
    readonly AudienceRoom? room;
    readonly Action? newPoll;
    bool windowed;
    ShowScreens screens;
    /// <summary>The audience windows, one for each display the slides fill (one in a window): the first is the main one's.</summary>
    readonly List<Window> audiences = [];
    Window? presenter;
    /// <summary>Windows Notcho closed itself: their closing doesn't end the show (a presenter window put away when a display goes).</summary>
    readonly HashSet<Window> putAway = [];
    bool closing;

    /// <param name="room">The audience view's room: what it puts over the slides, and its questions in the presenter window.</param>
    /// <param name="newPoll">Opens the form for a new poll, from the presenter window.</param>
    public SlideShowWindows(SlideShowSession session, SlideThumbnails thumbnails, IShowWindows platform, IDispatcher dispatcher, PresenterPageLocalized l, ShowScreens screens, bool windowed, AudienceRoom? room = null, Action? newPoll = null)
    {
        this.room = room;
        this.newPoll = newPoll;
        this.session = session;
        this.thumbnails = thumbnails;
        this.platform = platform;
        this.dispatcher = dispatcher;
        this.l = l;
        this.screens = screens;
        this.windowed = windowed;
    }

    public void Open()
    {
        this.audiences.Add(this.MakeAudience());
        this.Place(this.screens);
    }

    /// <summary>An audience window: the slides, and the audience view's code, question or poll over them on every one.</summary>
    Window MakeAudience()
    {
        var page = new ContentPage
        {
            BackgroundColor = Colors.Black,
            Padding = 0,
            SafeAreaEdges = SafeAreaEdges.None,
            Content = new ShowSurface(this.session.Controller, () => this.session.Next(fromClick: true))
        };
        // The audience view's code, question or poll results, over the slides when it puts one there.
        if (this.room != null)
            page.Content = new Grid { Children = { page.Content, new AudienceOverlay(this.room) } };
        return this.Make(page, this.session.Title, ShowWindowRole.Audience);
    }

    /// <summary>
    /// The main display the slides fill (the first chosen, or the one picked), or null while they're in a window: what
    /// follows the show (Draw from the phone) follows this one.
    /// </summary>
    public ShowDisplay? Screen { get; private set; }

    /// <summary>Every display the slides fill, the main one first; empty while they're in a window.</summary>
    public IReadOnlyList<ShowDisplay> Screens { get; private set; } = [];

    /// <summary>
    /// Where each window goes now: the slides on every chosen (or the picked) display, the presenter window on its own
    /// display if there's one for it; with a single display, the slides alone full screen (or both in windows). Called
    /// again when displays change or the choice does: a display unplugged mid-show takes its audience window with it (or
    /// moves the slides to one that's left) and the presenter window comes or goes.
    /// </summary>
    public void Place(ShowScreens screens)
    {
        this.screens = screens;
        var displays = this.platform.Displays;
        if (displays.Count == 0 || this.audiences.Count == 0)
            return;
        var layout = ShowPlacement.Place(displays, screens);
        // In a window the slides are one window to share, on the main display.
        IReadOnlyList<ShowDisplay> slides = this.windowed ? [layout.Main] : layout.Slides;
        this.Screen = this.windowed ? null : layout.Main;
        this.Screens = this.windowed ? [] : layout.Slides;

        // As many audience windows as displays to fill: the first, made with the show, always stays.
        while (this.audiences.Count > slides.Count)
        {
            var extra = this.audiences[^1];
            this.audiences.RemoveAt(this.audiences.Count - 1);
            this.PutAway(extra);
        }
        while (this.audiences.Count < slides.Count)
            this.audiences.Add(this.MakeAudience());

        // In a window the presenter window sits beside the slides unless None was chosen.
        var wantsPresenter = layout.Presenter != null || (this.windowed && !screens.PresenterNone);
        if (wantsPresenter && this.presenter == null)
            this.presenter = this.Make(new PresenterPage(this.session, this.thumbnails, this.l, this.room, this.newPoll), this.session.Title, ShowWindowRole.Presenter);
        else if (!wantsPresenter && this.presenter != null)
            this.CloseWindow(ref this.presenter);

        this.Arrange(slides, layout.Presenter);
    }

    /// <summary>
    /// Full screen or in a window, mid-show (the deck card's switch, or the phone's): the slides move between the two, and
    /// the presenter window comes or goes with them.
    /// </summary>
    public void SetWindowed(bool windowed)
    {
        if (windowed == this.windowed)
            return;
        this.windowed = windowed;
        this.Place(this.screens);
    }

    /// <summary>Puts the windows where they belong once they exist; a window still being made is placed when it's ready.</summary>
    void Arrange(IReadOnlyList<ShowDisplay> slides, ShowDisplay? presenterDisplay)
    {
        var audienceDisplay = slides[0];
        foreach (var (window, display) in this.audiences.Zip(slides).Where(x => x.First.Handler?.PlatformView != null))
        {
            if (this.windowed)
                this.platform.Windowed(window, display.Id, AudienceWindowed);
            else
                this.platform.FullScreen(window, display.Id);
        }

        var main = this.audiences[0];

        if (this.presenter?.Handler?.PlatformView != null)
        {
            var size = presenterDisplay is { } d && !this.windowed
                ? new Size(Math.Min(PresenterWindowed.Width, d.Frame.Width * 0.9), Math.Min(PresenterWindowed.Height, d.Frame.Height * 0.85))
                : PresenterWindowed;
            this.platform.Windowed(this.presenter, presenterDisplay?.Id ?? audienceDisplay.Id, size);
            // The presenter window takes the keyboard; the audience window keeps the room's view.
            this.platform.Present(this.presenter);
        }
        else if (this.presenter == null && main.Handler?.PlatformView != null)
            this.platform.Present(main);
    }

    Window Make(Page page, string title, ShowWindowRole role)
    {
        var window = new Window(page) { Title = title, Width = 960, Height = 540 };
        window.HandlerChanged += (_, _) =>
        {
            if (window.Handler?.PlatformView == null || this.closing)
                return;
            this.platform.Configure(window, role);
            // After the window's first layout, or the system puts it back where MAUI first asked for it.
            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () => this.Place(this.screens));
        };
        // Closed by hand (its close button, in a window): the show is over.
        window.Destroying += (_, _) =>
        {
            if (!this.closing && !this.putAway.Contains(window))
                this.session.End();
        };
        Application.Current?.OpenWindow(window);
        return window;
    }

    public void Close()
    {
        this.closing = true;
        this.CloseWindow(ref this.presenter);
        var audiences = this.audiences.ToList();
        this.audiences.Clear();
        foreach (var window in audiences)
            this.PutAway(window);
    }

    void CloseWindow(ref Window? window)
    {
        var closing = window;
        window = null;
        if (closing != null)
            this.PutAway(closing);
    }

    /// <summary>A window Notcho closes itself: its closing doesn't end the show.</summary>
    void PutAway(Window window)
    {
        this.putAway.Add(window);
        Application.Current?.CloseWindow(window);
    }
}
