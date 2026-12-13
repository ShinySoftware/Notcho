using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The invite screen: the audience view's code and address, full screen on the displays chosen (a lobby screen, or the
/// projector before the talk), with or without a slide show. Over the slides on a display that shows them, in their place
/// while it's up. Turning it on turns the audience view on first; it goes when the audience view stops, at Esc in one of
/// its windows (or in the show's, while it's up), or from the card, the Deck or the phone. Its windows follow the address
/// (the public link opening or closing) and the open deck's title as they change.
/// </summary>
/// <remarks>
/// Main thread. Optional like the show: a head without <see cref="IShowWindows"/> (Linux) has no invite screen. The
/// displays chosen are kept per computer; whether it's up isn't kept at all.
/// </remarks>
[Singleton(AsSelf = true)]
sealed class InviteScreens
{
    readonly AudienceService audience;
    readonly PresenterShowService shows;
    readonly DesktopSettings settings;
    readonly IDispatcher dispatcher;
    readonly IShowWindows? windows;
    /// <summary>The invite windows, one for each display covered, in the order of <see cref="Showing"/>.</summary>
    readonly List<Window> open = [];
    /// <summary>Windows Notcho closed itself: their closing doesn't put the invite away.</summary>
    readonly HashSet<Window> putAway = [];
    IDisposable? keys;

    public InviteScreens(AudienceService audience, PresenterShowService shows, DesktopSettings settings, IDispatcher dispatcher, IShowWindows? windows = null)
    {
        this.audience = audience;
        this.shows = shows;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.windows = windows;
        // Esc in the show's windows puts the invite away first, rather than ending the show behind it.
        shows.KeyFirst = this.DismissOnKey;
        // The audience view stopped: nothing left to invite to.
        audience.Changed += (_, _) =>
        {
            if (this.IsOn && !audience.IsRunning && !audience.IsBusy)
                this.TurnOff();
        };
        // A show started or moved: its windows were placed, and the invite goes back over them.
        shows.DeckChanged += (_, _) => this.Place();
        if (windows != null)
            windows.DisplaysChanged += (_, _) =>
            {
                this.Place();
                this.Changed?.Invoke(this, EventArgs.Empty);
            };
    }

    /// <summary>This head can put windows full screen, and the audience view can run here.</summary>
    public bool IsAvailable => this.windows != null && this.audience.IsAvailable;

    /// <summary>The invite is up.</summary>
    public bool IsOn { get; private set; }

    /// <summary>The connected displays, the primary first.</summary>
    public IReadOnlyList<ShowDisplay> Displays => this.windows?.Displays ?? [];

    /// <summary>The displays chosen, by id, in order; empty for automatic. A chosen one unplugged since is still listed.</summary>
    public IReadOnlyList<string> Chosen => this.settings.PresentationInviteDisplays;

    /// <summary>None of the chosen displays is connected: the invite goes where <see cref="InvitePlan"/> picks.</summary>
    public bool IsAutomatic => !this.Chosen.Any(id => this.Displays.Any(d => d.Id == id));

    /// <summary>The displays the invite covers (or would), the first chosen first.</summary>
    public IReadOnlyList<ShowDisplay> Showing => InvitePlan.Displays(this.Displays, this.Chosen);

    /// <summary>Turned on or off, or the displays changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Up or away; turning it on starts the audience view first if it's off.</summary>
    public Task ToggleAsync() => this.SetAsync(!this.IsOn);

    public async Task SetAsync(bool on)
    {
        if (!on)
        {
            this.TurnOff();
            return;
        }
        if (this.IsOn || !this.IsAvailable)
            return;
        if (!this.audience.IsRunning)
            await this.audience.StartAsync();
        if (!this.audience.IsRunning || this.IsOn)
            return;
        this.IsOn = true;
        this.keys = this.windows!.BeginInvite(this.DismissOnKey);
        this.Place();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A display added to the invite's, or taken off; all taken off, it goes where Notcho picks. Up, it moves at once.</summary>
    public void ToggleDisplay(string displayId) => this.Choose(InvitePlan.Toggle(this.Chosen, displayId));

    /// <summary>The invite back on the display Notcho picks.</summary>
    public void Automatic() => this.Choose([]);

    void Choose(string[] chosen)
    {
        this.settings.PresentationInviteDisplays = chosen;
        this.Place();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Esc while it's up puts it away (and nothing else); every other key is left to whoever has it.</summary>
    public bool DismissOnKey(string key)
    {
        if (!this.IsOn || key != "Escape")
            return false;
        this.dispatcher.Dispatch(this.TurnOff);
        return true;
    }

    void TurnOff()
    {
        if (!this.IsOn)
            return;
        this.IsOn = false;
        var closing = this.open.ToList();
        this.open.Clear();
        foreach (var window in closing)
            this.PutAway(window);
        this.keys?.Dispose();
        this.keys = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// As many invite windows as displays to cover, each full screen on its own, over the slides where there are some.
    /// Called again when displays change, the choice does or a show places its windows.
    /// </summary>
    void Place()
    {
        if (!this.IsOn || this.windows == null)
            return;
        var targets = this.Showing;
        if (targets.Count == 0)
            return;
        while (this.open.Count > targets.Count)
        {
            var extra = this.open[^1];
            this.open.RemoveAt(this.open.Count - 1);
            this.PutAway(extra);
        }
        while (this.open.Count < targets.Count)
            this.open.Add(this.Make());

        foreach (var (window, display) in this.open.Zip(targets).Where(x => x.First.Handler?.PlatformView != null))
            this.windows.FullScreen(window, display.Id);
        // Without a show in front, the invite takes the keyboard so Esc reaches it; during one the presenter keeps it.
        if (this.shows.Session == null && this.open[0].Handler?.PlatformView != null)
            this.windows.Present(this.open[0]);
    }

    Window Make()
    {
        var window = new Window(new ContentPage
        {
            BackgroundColor = Colors.Black,
            Padding = 0,
            SafeAreaEdges = SafeAreaEdges.None,
            Content = new InviteView(this.audience.Room, this.shows)
        })
        { Title = InviteView.WindowTitle, Width = 960, Height = 540 };
        window.HandlerChanged += (_, _) =>
        {
            if (window.Handler?.PlatformView == null || !this.IsOn || this.windows == null)
                return;
            this.windows.Configure(window, ShowWindowRole.Invite);
            // After the window's first layout, or the system puts it back where MAUI first asked for it.
            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), this.Place);
        };
        // Closed some other way (the system's own close): the invite is put away.
        window.Destroying += (_, _) =>
        {
            if (!this.putAway.Remove(window))
                this.dispatcher.Dispatch(this.TurnOff);
        };
        Application.Current?.OpenWindow(window);
        return window;
    }

    void PutAway(Window window)
    {
        this.putAway.Add(window);
        Application.Current?.CloseWindow(window);
    }
}
