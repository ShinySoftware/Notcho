using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A running show's windows: the audience window (the slides, full screen on the chosen display or in a window to share)
/// and, with a second display or in a window, the presenter window. Placed through the head's <see cref="IShowWindows"/>
/// once each has its native window, and placed again when displays come or go.
/// </summary>
/// <remarks>Main thread. Closing either window by hand ends the show.</remarks>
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
    string? displayId;
    Window? audience;
    Window? presenter;
    /// <summary>Windows Notcho closed itself: their closing doesn't end the show (a presenter window put away when a display goes).</summary>
    readonly HashSet<Window> putAway = [];
    bool closing;

    /// <param name="room">The audience view's room: what it puts over the slides, and its questions in the presenter window.</param>
    /// <param name="newPoll">Opens the form for a new poll, from the presenter window.</param>
    public SlideShowWindows(SlideShowSession session, SlideThumbnails thumbnails, IShowWindows platform, IDispatcher dispatcher, PresenterPageLocalized l, string? displayId, bool windowed, AudienceRoom? room = null, Action? newPoll = null)
    {
        this.room = room;
        this.newPoll = newPoll;
        this.session = session;
        this.thumbnails = thumbnails;
        this.platform = platform;
        this.dispatcher = dispatcher;
        this.l = l;
        this.displayId = displayId;
        this.windowed = windowed;
    }

    public void Open()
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
        this.audience = this.Make(page, this.session.Title, ShowWindowRole.Audience);
        this.Place(this.displayId);
    }

    /// <summary>
    /// Where each window goes now: the slides on the chosen (or picked) display, the presenter window on another one if
    /// there is one; with a single display, the slides alone full screen (or both in windows). Called again when
    /// displays change: a display unplugged mid-show moves the slides to one that's left and closes the presenter window.
    /// </summary>
    /// <summary>The display the slides fill, or null while they're in a window.</summary>
    public ShowDisplay? Screen { get; private set; }

    public void Place(string? displayId)
    {
        this.displayId = displayId;
        var displays = this.platform.Displays;
        if (displays.Count == 0 || this.audience == null)
            return;
        var (audienceDisplay, presenterDisplay) = ShowPlacement.Place(displays, displayId);
        this.Screen = this.windowed ? null : audienceDisplay;
        var wantsPresenter = this.windowed || presenterDisplay != null;
        if (wantsPresenter && this.presenter == null)
            this.presenter = this.Make(new PresenterPage(this.session, this.thumbnails, this.l, this.room, this.newPoll), this.session.Title, ShowWindowRole.Presenter);
        else if (!wantsPresenter && this.presenter != null)
            this.CloseWindow(ref this.presenter);

        this.Arrange(audienceDisplay, presenterDisplay);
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
        this.Place(this.displayId);
    }

    /// <summary>Puts the windows where they belong once they exist; a window still being made is placed when it's ready.</summary>
    void Arrange(ShowDisplay audienceDisplay, ShowDisplay? presenterDisplay)
    {
        if (this.audience?.Handler?.PlatformView != null)
        {
            if (this.windowed)
                this.platform.Windowed(this.audience, audienceDisplay.Id, AudienceWindowed);
            else
                this.platform.FullScreen(this.audience, audienceDisplay.Id);
        }

        if (this.presenter?.Handler?.PlatformView != null)
        {
            var size = presenterDisplay is { } d && !this.windowed
                ? new Size(Math.Min(PresenterWindowed.Width, d.Frame.Width * 0.9), Math.Min(PresenterWindowed.Height, d.Frame.Height * 0.85))
                : PresenterWindowed;
            this.platform.Windowed(this.presenter, presenterDisplay?.Id ?? audienceDisplay.Id, size);
            // The presenter window takes the keyboard; the audience window keeps the room's view.
            this.platform.Present(this.presenter);
        }
        else if (this.presenter == null && this.audience?.Handler?.PlatformView != null)
            this.platform.Present(this.audience);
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
            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () => this.Place(this.displayId));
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
        this.CloseWindow(ref this.audience);
    }

    void CloseWindow(ref Window? window)
    {
        var closing = window;
        window = null;
        if (closing == null)
            return;
        this.putAway.Add(closing);
        Application.Current?.CloseWindow(closing);
    }
}
