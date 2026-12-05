namespace Notcho.Chips;

public sealed class TabOptions
{
    readonly List<(Type Service, Action<object, EventHandler> Add, Action<object, EventHandler> Remove)> rebuildOn = [];
    readonly List<Type> refreshWhileShown = [];

    /// <summary>The tab's id when a chip has more than one; the chip's id otherwise. Stored in settings: never renamed.</summary>
    public string? Id { get; set; }

    public string Symbol { get; set; } = "questionmark";

    /// <summary>The tab's name, in the language Notcho shows.</summary>
    public Func<IServiceProvider, string> Name { get; set; } = _ => "";

    /// <summary>Where All tabs lists it.</summary>
    public TabGroup Group { get; set; } = TabGroup.Tools;

    public bool OnStripByDefault { get; set; }

    public bool CanBeWidget { get; set; } = true;

    public TabSize Size { get; set; } = TabSize.Fit;

    /// <summary>Whether this platform can show it (a camera, a contacts store).</summary>
    public Func<IServiceProvider, bool> IsAvailable { get; set; } = _ => true;

    /// <summary>The tab ticks every second in place (a countdown, a meter): <see cref="Views.ILiveView.Tick"/>.</summary>
    public bool Ticks { get; set; }

    public IReadOnlyList<(Type Service, Action<object, EventHandler> Add, Action<object, EventHandler> Remove)> RebuildOnEvents => this.rebuildOn;

    public IReadOnlyList<Type> RefreshWhileShownServices => this.refreshWhileShown;

    /// <summary>Rebuilds the tab whenever <typeparamref name="T"/> raises the event given.</summary>
    public TabOptions RebuildOn<T>(Action<T, EventHandler> add, Action<T, EventHandler> remove) where T : class
    {
        this.rebuildOn.Add((typeof(T), (s, h) => add((T)s, h), (s, h) => remove((T)s, h)));
        return this;
    }

    /// <summary>Asked to refresh about once a minute while the tab shows; the service decides what's stale.</summary>
    public TabOptions RefreshWhileShown<T>() where T : class, IRefreshable
    {
        this.refreshWhileShown.Add(typeof(T));
        return this;
    }
}

/// <summary>All tabs' sections.</summary>
public enum TabGroup { Now, Info, Tools, Files, System }

/// <summary>Fit: sized to what it shows. Grows: to the height the panel is dragged to. OwnSize: has its own size setting.</summary>
public enum TabSize { Fit, Grows, OwnSize }
