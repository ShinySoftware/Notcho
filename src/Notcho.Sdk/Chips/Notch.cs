namespace Notcho.Chips;

/// <summary>
/// One notch (there's one on each display it's shown on), as a chip's <see cref="NotchBehaviour"/> sees it: what it's
/// showing, and what a chip can ask of it.
/// </summary>
public interface INotch
{
    /// <summary>The panel is open.</summary>
    bool IsOpen { get; }

    /// <summary>The tab the panel is on, or was last on.</summary>
    string Tab { get; }

    /// <summary>The panel is open on <paramref name="tab"/>.</summary>
    bool IsShowing(string tab) => this.IsOpen && this.Tab == tab;

    /// <summary>The open tab's view, for a chip that updates it in place rather than building it again.</summary>
    View? Body { get; }

    bool IsPointerOver { get; }

    /// <summary>Opens the panel on a tab (or moves it there), as a click on the tab would.</summary>
    void Open(string tab);

    /// <summary>
    /// Opens the panel on a tab for a moment, to say something (a new song), then closes after <paramref name="hold"/>
    /// unless hovered - handing back the tab it was on, so the user's own tab isn't changed. Not if it's already open.
    /// </summary>
    void PopOpen(string tab, TimeSpan hold);

    /// <summary>Builds the tab again if it's showing.</summary>
    void Rebuild(string tab);

    /// <summary>The panel closes, after <paramref name="hold"/> or the usual moment, unless the pointer is on it or it's pinned.</summary>
    void CloseSoon(TimeSpan? hold = null);

    /// <summary>Something started or stopped counting seconds: the notch's clock is set again (see <see cref="NotchBehaviour.NeedsSeconds"/>).</summary>
    void Tick();

    /// <summary>What the closed notch shows may have changed: it's drawn again if so, and so is the neck the open panel hangs from.</summary>
    void RefreshPeek();
}

/// <summary>
/// What a chip does on each notch beyond rebuilding its tab: opening it when something needs answering (a phone
/// pairing, files offered), holding the panel open while busy, updating a tab in place. One is made for each notch
/// (registered with <see cref="ChipBuilder.Notch{T}"/>) and disposed with it.
/// </summary>
public abstract class NotchBehaviour : IDisposable
{
    readonly List<Action> undo = [];

    /// <summary>Hooks up to the chip's services for <paramref name="notch"/>, with <see cref="On"/>.</summary>
    public abstract void Attach(INotch notch);

    /// <summary>Something this chip shows counts seconds now (a countdown running, a recording's length).</summary>
    public virtual bool NeedsSeconds(INotch notch) => false;

    /// <summary>The panel stays open even when the pointer leaves: something's being typed, recorded or answered.</summary>
    public virtual bool HoldsOpen(INotch notch) => false;

    /// <summary>On the notch's clock: every second while anything needs seconds, else every minute.</summary>
    public virtual void OnTick(INotch notch) { }

    /// <summary>Subscribes to an event until the notch goes.</summary>
    protected void On(Action<EventHandler> add, Action<EventHandler> remove, Action changed)
    {
        EventHandler handler = (_, _) => changed();
        add(handler);
        this.undo.Add(() => remove(handler));
    }

    /// <summary>Subscribes to an event with arguments until the notch goes.</summary>
    protected void On<T>(Action<EventHandler<T>> add, Action<EventHandler<T>> remove, Action<T> changed)
    {
        EventHandler<T> handler = (_, e) => changed(e);
        add(handler);
        this.undo.Add(() => remove(handler));
    }

    /// <summary>The notch went: stop anything the behaviour started on its own (a polling loop).</summary>
    protected virtual void Detached() { }

    public void Dispose()
    {
        foreach (var remove in this.undo)
            remove();
        this.undo.Clear();
        this.Detached();
        GC.SuppressFinalize(this);
    }
}
