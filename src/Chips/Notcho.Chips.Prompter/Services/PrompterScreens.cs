using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The teleprompter screen: the script large and black, covering a display (a second monitor, an iPad by Sidecar, the
/// monitor under a teleprompter's glass), flipped when the glass needs it. It reads along with the notch: the same place,
/// the same word. Esc in it, or the script ending, puts it away; so does the button on the tab, the Deck or Settings.
/// </summary>
/// <remarks>
/// Main thread. A show window (<see cref="IShowWindows"/>, the <see cref="ShowWindowRole.Prompter"/> role), so a head
/// without them (Linux) has no screen. Which display, the flip and the text size are kept per computer.
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class PrompterScreens
{
    readonly TeleprompterService prompter;
    readonly PrompterSettings settings;
    readonly IDispatcher dispatcher;
    readonly IShowWindows? windows;
    Window? window;
    PrompterScreenPage? page;
    IDisposable? keys;
    /// <summary>Notcho closed the window itself: its closing isn't someone closing the screen.</summary>
    bool closing;

    public PrompterScreens(TeleprompterService prompter, PrompterSettings settings, IDispatcher dispatcher, IShowWindows? windows = null)
    {
        this.prompter = prompter;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.windows = windows;
        prompter.Stopped += (_, _) => this.Hide();
        prompter.WordChanged += (_, _) => this.page?.ShowWord();
        prompter.Scrolled += (_, _) => this.page?.Scroll();
        prompter.StateChanged += (_, _) => this.page?.ShowState();
        prompter.SpeakingChanged += (_, _) => this.page?.ShowState();
        settings.Changed += (_, key) =>
        {
            if (!this.IsOn)
                return;
            if (key == nameof(PrompterSettings.TeleprompterScreenDisplay))
                this.Place();
            // Anything the screen draws with: drawn again, in place.
            else if (key is nameof(PrompterSettings.TeleprompterScript) or nameof(PrompterSettings.TeleprompterFont) or nameof(PrompterSettings.TeleprompterHighlight)
                or nameof(PrompterSettings.TeleprompterScreenFlip) or nameof(PrompterSettings.TeleprompterScreenFontSize) or nameof(PrompterSettings.TeleprompterHideFromShare))
                this.Draw();
        };
        if (windows != null)
            windows.DisplaysChanged += (_, _) =>
            {
                this.Place();
                this.Changed?.Invoke(this, EventArgs.Empty);
            };
    }

    /// <summary>This head can cover a display with a window.</summary>
    public bool IsAvailable => this.windows != null;

    /// <summary>The screen is up.</summary>
    public bool IsOn => this.window != null;

    /// <summary>The connected displays, the primary first.</summary>
    public IReadOnlyList<ShowDisplay> Displays => this.windows?.Displays ?? [];

    /// <summary>
    /// The display it covers: the one picked while it's connected, else the first that's neither built in nor the
    /// primary (the one a teleprompter or a second monitor is on, also on a desktop with no built-in screen, where the
    /// primary isn't built in either), else the first that isn't built in, else the primary.
    /// </summary>
    public ShowDisplay? Display
    {
        get
        {
            var displays = this.Displays;
            return displays.FirstOrDefault(d => d.Id == this.settings.TeleprompterScreenDisplay)
                ?? displays.Skip(1).FirstOrDefault(d => !d.IsBuiltIn)
                ?? displays.FirstOrDefault(d => !d.IsBuiltIn)
                ?? displays.FirstOrDefault();
        }
    }

    /// <summary>Up or away, or the displays changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public void Toggle()
    {
        if (this.IsOn)
            this.Hide();
        else
            this.Show();
    }

    public void Show()
    {
        if (this.IsOn || this.windows == null || this.Display is not { } display)
            return;
        this.page = new PrompterScreenPage(this.prompter, this.settings, display.Frame.Size);
        var window = new Window(this.page) { Title = "Notcho", Width = display.Frame.Width, Height = display.Frame.Height };
        this.window = window;
        window.HandlerChanged += (_, _) =>
        {
            if (window.Handler?.PlatformView == null || this.window != window || this.windows == null)
                return;
            this.windows.Configure(window, ShowWindowRole.Prompter);
            // After the window's first layout, or the system puts it back where MAUI first asked for it.
            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), this.Place);
        };
        // Closed some other way (the system's own close): the screen is away.
        window.Destroying += (_, _) =>
        {
            if (!this.closing && this.window == window)
                this.Gone();
        };
        this.keys = this.windows.BeginPrompter(this.OnKey);
        Application.Current?.OpenWindow(window);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Hide()
    {
        if (this.window is not { } window)
            return;
        this.closing = true;
        Application.Current?.CloseWindow(window);
        this.closing = false;
        this.Gone();
    }

    void Gone()
    {
        this.window = null;
        this.page = null;
        this.keys?.Dispose();
        this.keys = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    bool OnKey(string key)
    {
        var move = PrompterKeys.Move(key);
        if (move == PrompterMove.None)
            return false;
        this.dispatcher.Dispatch(() =>
        {
            this.prompter.Move(move);
            // Esc with the teleprompter already still: the screen goes all the same.
            if (move == PrompterMove.Stop)
                this.Hide();
        });
        return true;
    }

    /// <summary>Full screen on its display, taking the keyboard so the keys while reading reach it.</summary>
    void Place()
    {
        if (this.window is not { Handler.PlatformView: not null } window || this.windows == null || this.Display is not { } display)
            return;
        this.windows.FullScreen(window, display.Id);
        this.windows.Present(window);
        if (this.page != null && this.page.Room != display.Frame.Size)
            this.Draw();
    }

    /// <summary>Drawn again at the display's size, with the settings as they are now.</summary>
    void Draw()
    {
        if (this.window == null || this.Display is not { } display)
            return;
        this.page = new PrompterScreenPage(this.prompter, this.settings, display.Frame.Size);
        this.window.Page = this.page;
    }
}
