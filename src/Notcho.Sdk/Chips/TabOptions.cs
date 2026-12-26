namespace Notcho.Chips;

public sealed class TabOptions
{
    readonly List<(Type Service, Func<object, EventHandler, Action> Subscribe)> rebuildOn = [];
    readonly List<Type> refreshWhileShown = [];

    /// <summary>The tab's id when a chip has more than one; the chip's id otherwise. Stored in settings: never renamed.</summary>
    public string? Id { get; set; }

    public string Symbol { get; set; } = "questionmark";

    /// <summary>The tab's name, in the language Notcho shows.</summary>
    public Func<IServiceProvider, string> Name { get; set; } = _ => "";

    /// <summary>
    /// Other words Settings' search finds the tab by, in the language Notcho shows: comma separated, each a word or a
    /// phrase ("camera, webcam, video call" finds Mirror for "camera" or "video"). Its name is always searched too.
    /// </summary>
    public Func<IServiceProvider, string> Keywords { get; set; } = _ => "";

    /// <summary>
    /// One short line saying what the tab is for, in the language Notcho shows: under its name in All tabs, for someone
    /// who doesn't know it yet. What it does for the person, never how it works.
    /// </summary>
    public Func<IServiceProvider, string> About { get; set; } = _ => "";

    /// <summary>Where All tabs lists it.</summary>
    public TabGroup Group { get; set; } = TabGroup.Tools;

    /// <summary>Its place within its group in All tabs, and among the parts of the tab it's part of.</summary>
    public int GroupOrder { get; set; } = 100;

    /// <summary>
    /// The id of the tab it's a part of (Units of Calculator): it has no row of its own in the panel's list, and shows in
    /// the panel under a switch along the top of that tab, a segment for each part. It's a tab all the same, by its own id
    /// (a favourite of it is its host's; opening it, a tour, a Deck key or the search open the host on it), with its own
    /// gear, widget and settings. Where the host isn't there it has a row of its own again.
    /// </summary>
    public string? PartOf { get; set; }

    /// <summary>
    /// Its name on its family's switch, when that isn't its name in the list: a host named for the whole family (Clean, in the
    /// list) says which part it is itself (Disk space, beside Keyboard and screen). Null for its name.
    /// </summary>
    public Func<IServiceProvider, string>? PartName { get; set; }

    /// <summary>
    /// Its own row at the top of the panel's list, above the favourites, for everyone: never a favourite and never in its
    /// group's list. For the one tab that's where a day starts (Today); a tab that merely matters is a favourite.
    /// </summary>
    public bool AboveFavourites { get; set; }

    /// <summary>Its place on a new install's strip; null to start in All tabs.</summary>
    public int? StripByDefault { get; set; }

    /// <summary>Can be a desktop widget: not a tab tied to the notch itself (files dropped on it, the camera behind it).</summary>
    public bool CanBeWidget { get; set; } = true;

    /// <summary>Whether this platform can show it (a camera, a contacts store).</summary>
    public Func<IServiceProvider, bool> IsAvailable { get; set; } = _ => true;

    /// <summary>Opened (by a click on its tab, All tabs, a part of the closed notch or a chip): fetch what it shows, go back to its start.</summary>
    public Action<IServiceProvider>? OnOpen { get; set; }

    /// <summary>The tab a click on one of this tab's parts opens when this one is turned off (Processes for System).</summary>
    public string? Cousin { get; set; }

    /// <summary>
    /// Files dragged over the notch open this tab, which draws the drop targets offered for them (see
    /// <see cref="IDropTargetsView"/>) and takes them itself otherwise: the tray.
    /// </summary>
    public bool IsDropTab { get; set; }

    /// <summary>The tab has a play button of its own, so the controls along the bottom leave theirs out.</summary>
    public bool HasOwnPlayButton { get; set; }

    /// <summary>The panel's width while this tab shows, when it isn't the usual (the Teleprompter's is set in Settings).</summary>
    public Func<IServiceProvider, double>? Width { get; set; }

    /// <summary>
    /// The tab has a height of its own (the Teleprompter's), so the panel fits it rather than the height dragged to,
    /// and dragging the panel's edge changes the tab's own height by as much.
    /// </summary>
    public Action<IServiceProvider, double>? ResizeBy { get; set; }

    /// <summary>What rebuilds the tab: each subscribes a handler to its service, and returns how to take it off again.</summary>
    public IReadOnlyList<(Type Service, Func<object, EventHandler, Action> Subscribe)> RebuildOnEvents => this.rebuildOn;

    public IReadOnlyList<Type> RefreshWhileShownServices => this.refreshWhileShown;

    /// <summary>Rebuilds the tab (in the panel or a desktop widget) whenever <typeparamref name="T"/> raises the event given.</summary>
    public TabOptions RebuildOn<T>(Action<T, EventHandler> add, Action<T, EventHandler> remove) where T : class
    {
        this.rebuildOn.Add((typeof(T), (s, h) =>
        {
            add((T)s, h);
            return () => remove((T)s, h);
        }));
        return this;
    }

    /// <summary>
    /// Rebuilds the tab whenever <typeparamref name="T"/> raises the event given and <paramref name="when"/> says so: not
    /// while text is typed in the tab, which updates itself then.
    /// </summary>
    public TabOptions RebuildOn<T>(Action<T, EventHandler> add, Action<T, EventHandler> remove, Func<T, bool> when) where T : class
    {
        this.rebuildOn.Add((typeof(T), (s, h) =>
        {
            EventHandler filtered = (o, e) =>
            {
                if (when((T)s))
                    h(o, e);
            };
            add((T)s, filtered);
            return () => remove((T)s, filtered);
        }));
        return this;
    }

    /// <summary>Rebuilds the tab whenever one of <paramref name="keys"/> changes in the chip's settings: what it draws with.</summary>
    public TabOptions RebuildOnSettings<T>(params string[] keys) where T : ChipSettings
    {
        this.rebuildOn.Add((typeof(T), (s, h) =>
        {
            EventHandler<string> changed = (o, key) =>
            {
                if (keys.Contains(key))
                    h(o, EventArgs.Empty);
            };
            ((T)s).Changed += changed;
            return () => ((T)s).Changed -= changed;
        }));
        return this;
    }

    /// <summary>Asked to refresh about once a minute while the tab shows; the service decides what's stale.</summary>
    public TabOptions RefreshWhileShown<T>() where T : class, IRefreshable
    {
        this.refreshWhileShown.Add(typeof(T));
        return this;
    }
}

/// <summary>All tabs' sections, in order.</summary>
public enum TabGroup { Now, Info, Tools, Files, System }
