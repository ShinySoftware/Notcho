using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The poll editor: the audience view's polls in a window of their own, one at a time, listed down its side with the one
/// picked written beside them (see <see cref="PollEditorPage"/>). Opened from the Polls card, the presenter window and
/// Settings ▸ Presentation; asked for again while it's open, it comes to the front on the poll asked for.
/// </summary>
/// <remarks>Main thread.</remarks>
[Singleton(AsSelf = true)]
sealed class PollEditor
{
    readonly PollLibrary library;
    readonly AudienceRoom room;
    /// <summary>For the show service, looked up as the window opens: it takes this editor itself, for the presenter window.</summary>
    readonly IServiceProvider services;
    readonly IPlatformShell shell;
    readonly INotches notches;
    readonly PollEditorPageLocalized l;
    Window? window;
    PollEditorPage? page;

    public PollEditor(PollLibrary library, AudienceRoom room, IServiceProvider services, IPlatformShell shell, INotches notches, Notcho.Views.PollEditorPageLocalized l)
    {
        this.library = library;
        this.room = room;
        this.services = services;
        this.shell = shell;
        this.notches = notches;
        this.l = l;
    }

    public bool IsOpen => this.window != null;

    /// <summary>A new, empty poll at the end of the list, open in the editor to be written.</summary>
    public void New() => this.Show(this.library.Add());

    /// <summary>The editor in front, on the poll asked for (else the one it was on, else the first).</summary>
    public void Show(string? pollId = null)
    {
        Usage.Screen("window/polls");
        if (!this.shell.PresentsAboveNotch)
            this.notches.FoldAway();

        if (this.window == null || this.page == null)
        {
            var page = new PollEditorPage(this.library, this.room, this.services.GetRequiredService<PresenterShowService>(), this.l);
            var window = new Window(page) { Title = this.l.WindowTitle, Width = 940, Height = 680 };
            window.Destroying += (_, _) =>
            {
                if (this.window != window)
                    return;
                this.window = null;
                this.page = null;
            };
            this.window = window;
            this.page = page;
            Application.Current?.OpenWindow(window);
        }

        if (pollId != null)
            this.page.Pick(pollId);
        this.shell.Present(this.window);
    }
}
