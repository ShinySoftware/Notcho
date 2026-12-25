using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The poll editor: a screen of the Presentation tab, in the open panel (see <see cref="Views.PollsScreen"/>), with the
/// polls along its top and the one picked written under them. Opened from the Polls card, and from Settings ▸ Presentation
/// and the presenter window, which open the panel on it. Everything it has open (the poll picked, what's typed and not yet
/// saved, which box has the keyboard, a Delete waiting for its second press) is kept here, as the tab is built again on
/// every change. On a head whose panel can't be typed in (<see cref="IPlatformUi.CanTypeInPanel"/>), the same screen
/// is in a window of its own instead, as Settings is there.
/// </summary>
/// <remarks>Main thread.</remarks>
[Singleton(AsSelf = true)]
sealed class PollEditor
{
    /// <summary>How long a box handed the keyboard (the next option after Return) has to be built and take it.</summary>
    static readonly TimeSpan HandOverFor = TimeSpan.FromSeconds(2);

    /// <summary>The window's width, on a head whose panel can't be typed in.</summary>
    const double WindowWidth = 680;

    readonly PollLibrary library;
    readonly INotches notches;
    readonly IPlatformShell shell;
    /// <summary>For the screen's own services, looked up as the window opens: the show service takes this editor itself.</summary>
    readonly IServiceProvider services;
    Window? window;
    ContentPage? page;
    bool roomOpen;
    readonly Dictionary<string, PollDraft> drafts = new(StringComparer.Ordinal);
    object? typingBox;
    Func<bool>? hasKeyboard;
    string? handOver;
    DateTimeOffset handOverAt;

    public PollEditor(PollLibrary library, AudienceService audience, INotches notches, IPlatformShell shell, IServiceProvider services)
    {
        this.library = library;
        this.notches = notches;
        this.shell = shell;
        this.services = services;
        // The audience card follows votes and questions; the editor only the audience view going on or off (its Ask now),
        // as building the tab again for every vote would take the keyboard from a box being typed in.
        audience.Changed += (_, _) =>
        {
            var open = audience.Room.IsOpen;
            var changed = open != this.roomOpen;
            this.roomOpen = open;
            if (!this.IsOpen || changed)
                this.Raise();
        };
        library.Changed += (_, _) => this.page?.Dispatcher.Dispatch(this.BuildWindow);
    }

    /// <summary>The tab shows the editor rather than its cards.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The poll being written; the first when none is picked or it's gone.</summary>
    public string? Picked { get; private set; }

    /// <summary>The poll waiting for its Delete to be pressed again.</summary>
    public string? Confirming { get; private set; }

    /// <summary>
    /// The editor was opened, closed or moved to another poll, or (while it's closed) the audience card has something new:
    /// the Presentation tab is built again.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Typing in the editor started or stopped. Not <see cref="Changed"/>, which would build the tab again under it.</summary>
    public event EventHandler? TypingChanged;

    /// <summary>The editor on the tab, on the poll asked for (else the one it was on).</summary>
    public void Show(string? pollId = null)
    {
        if (pollId != null)
            this.Picked = pollId;
        this.Confirming = null;
        if (!Ui.Platform.CanTypeInPanel)
        {
            this.OpenWindow();
            return;
        }
        if (!this.IsOpen)
            Usage.Screen("presentation/polls");
        this.IsOpen = true;
        this.Raise();
    }

    /// <summary>The editor from outside the tab (Settings, the presenter window): the panel opens on it.</summary>
    public void ShowInPanel(string? pollId = null)
    {
        this.Show(pollId);
        if (Ui.Platform.CanTypeInPanel)
            this.notches.OpenPinned("Presentation");
    }

    /// <summary>A new, empty poll at the end of the list, open in the editor, its question box taking the keyboard.</summary>
    public void New()
    {
        var id = this.library.Add();
        this.HandOver(QuestionKey(id));
        this.Show(id);
    }

    /// <summary>A new poll from outside the tab: the panel opens on it.</summary>
    public void NewInPanel()
    {
        this.New();
        if (Ui.Platform.CanTypeInPanel)
            this.notches.OpenPinned("Presentation");
    }

    /// <summary>Back to the tab's cards. What's typed and not saved is kept for when it's opened again.</summary>
    public void Close()
    {
        this.IsOpen = false;
        this.Confirming = null;
        this.Raise();
    }

    public void Pick(string id)
    {
        this.Picked = id;
        this.Confirming = null;
        this.Raise();
    }

    public void AskToDelete(string? id)
    {
        this.Confirming = id;
        this.Raise();
    }

    // ---------------------------------------------------------------------------------------------
    // What's typed
    // ---------------------------------------------------------------------------------------------

    public static string QuestionKey(string id) => $"question:{id}";

    public static string OptionKey(string id, int index) => $"option:{id}:{index}";

    /// <summary>The poll's text as typed and not yet saved, or null when nothing is.</summary>
    public PollDraft? Draft(string id) => this.drafts.GetValueOrDefault(id);

    /// <summary>Something was typed in one of the poll's boxes: its draft, made from the poll as it's kept if it had none.</summary>
    public PollDraft Typed(SavedPoll poll)
    {
        if (!this.drafts.TryGetValue(poll.Id, out var draft))
        {
            draft = PollDraft.Of(poll);
            this.drafts[poll.Id] = draft;
        }
        return draft;
    }

    /// <summary>The draft kept as the poll's text: what Save and Return do. Nothing when there's no draft.</summary>
    public void Save(string id)
    {
        if (!this.drafts.Remove(id, out var draft))
            return;
        var before = String.Join("\n", SavedPolls.Format(this.library.Polls));
        this.library.SetText(id, draft.Question, draft.Options);
        // The library's change builds the tab again; the same text kept doesn't change it, and still takes the Unsaved row
        // away. Never both: a second build would lose the keyboard the first handed on.
        if (String.Join("\n", SavedPolls.Format(this.library.Polls)) == before)
            this.Raise();
    }

    /// <summary>The draft thrown away: the poll as it's kept.</summary>
    public void Revert(string id)
    {
        this.drafts.Remove(id);
        this.Raise();
    }

    /// <summary>A poll deleted, its draft with it.</summary>
    public void Delete(string id)
    {
        this.drafts.Remove(id);
        this.Confirming = null;
        this.library.Delete(id);
    }

    // ---------------------------------------------------------------------------------------------
    // The keyboard, as the Tasks tab keeps it
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A box in the editor has the keyboard now, which holds the panel open. Asked of the box each time, never remembered:
    /// a box can lose the keyboard without saying so (thrown away as the tab's built again, another app clicked).
    /// </summary>
    public bool IsTyping => this.hasKeyboard?.Invoke() == true;

    /// <summary>The box of this key in the tab built next takes the keyboard: the next option after Return, a new poll's question.</summary>
    public void HandOver(string key)
    {
        this.handOver = key;
        this.handOverAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Whether a box just made is the one handed the keyboard, lately: once only.</summary>
    public bool TakesOver(string key)
    {
        if (this.handOver != key || DateTimeOffset.UtcNow - this.handOverAt > HandOverFor)
            return false;
        this.handOver = null;
        return true;
    }

    /// <summary>A box was clicked in, or took the keyboard handed it.</summary>
    public void StartTyping(object box, Func<bool> hasKeyboard)
    {
        this.typingBox = box;
        this.hasKeyboard = hasKeyboard;
        this.TypingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The box typed in lost the keyboard; only it stops the typing, not one the tab's rebuilding threw away.</summary>
    public void StopTyping(object box)
    {
        if (this.typingBox != box)
            return;
        this.typingBox = null;
        this.hasKeyboard = null;
        this.TypingChanged?.Invoke(this, EventArgs.Empty);
    }

    void Raise()
    {
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.BuildWindow();
    }

    // ---------------------------------------------------------------------------------------------
    // The window, where the panel can't be typed in
    // ---------------------------------------------------------------------------------------------

    void OpenWindow()
    {
        Usage.Screen("window/polls");
        if (this.window == null)
        {
            this.page = new ContentPage { BackgroundColor = Ui.Surface };
            this.page.Title = this.services.GetRequiredService<PollsScreenLocalized>().WindowTitle;
            this.window = new Window(this.page) { Width = WindowWidth + 48, Height = 720 };
            this.window.Destroying += (_, _) =>
            {
                this.window = null;
                this.page = null;
            };
            this.BuildWindow();
            Application.Current?.OpenWindow(this.window);
        }
        else
        {
            this.BuildWindow();
        }
        this.shell.Present(this.window);
    }

    void BuildWindow()
    {
        if (this.page == null)
            return;
        var screen = new PollsScreen(this, this.library, this.services.GetRequiredService<AudienceService>().Room, this.services.GetRequiredService<PresenterShowService>(),
            this.services.GetRequiredService<PollsScreenLocalized>(), WindowWidth, inWindow: true);
        this.page.Content = new ScrollView { Content = screen, Padding = new Thickness(24, 20) };
    }
}

/// <summary>A poll's text as it's being typed: its question and all six option boxes.</summary>
sealed class PollDraft
{
    public string Question { get; set; } = "";

    public string[] Options { get; } = new string[AudienceRoom.MaxOptions];

    public static PollDraft Of(SavedPoll poll)
    {
        var draft = new PollDraft { Question = poll.Question };
        for (var i = 0; i < AudienceRoom.MaxOptions; i++)
            draft.Options[i] = i < poll.Options.Count ? poll.Options[i] : "";
        return draft;
    }
}
