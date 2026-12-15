using Notcho.Platform;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The computer's own switches, beside the deck's sound and brightness: light or dark mode (a key that switches between
/// them, lit in dark mode, and one that sets whichever it says), and locking the screen. Each is the system's real
/// setting, through the head's <see cref="IDesktopAppearance"/> (the same one presentation mode sets) and
/// <see cref="IScreenLock"/>; a head without one hides its keys. Ids, and the appearance names they store, are saved in
/// deck layouts: never renamed.
/// </summary>
sealed class SystemDeckActions : IDeckActionSource
{
    public const string ToggleId = "appearance.toggle";
    public const string SetId = "appearance.set";
    public const string LockId = "system.lock";

    /// <summary>The light or dark key's setting, saved in deck layouts: never renamed.</summary>
    public const string AppearanceParameter = "appearance";

    /// <summary>
    /// How long a reading of the appearance is trusted: the deck reads its keys' states every second while it shows, and
    /// on Linux each reading runs gsettings. A change made by hand shows within this.
    /// </summary>
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(2);

    readonly IDesktopAppearance? appearance;
    readonly IScreenLock? screenLock;
    readonly TimeProvider time;
    readonly SystemDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    bool? dark;
    DateTimeOffset readAt = DateTimeOffset.MinValue;

    public SystemDeckActions(IEnumerable<IDesktopAppearance> appearances, IEnumerable<IScreenLock> locks, TimeProvider time, SystemDeckActionsLocalized l)
    {
        this.appearance = appearances.FirstOrDefault();
        this.screenLock = locks.FirstOrDefault();
        this.time = time;
        this.l = l;
        this.actions = this.Build().ToList();
    }

    /// <summary>Straight after sound and brightness, before Keep Awake.</summary>
    public int Order => 25;

    public IEnumerable<DeckAction> Actions => this.actions;

    public event EventHandler? Changed;

    /// <summary>The appearance a light or dark key sets: its own, or dark for one it can't read.</summary>
    public static DesktopAppearance AppearanceOf(Deck.DeckKey key)
        => key.Parameter(AppearanceParameter) == nameof(DesktopAppearance.Light) ? DesktopAppearance.Light : DesktopAppearance.Dark;

    IEnumerable<DeckAction> Build()
    {
        var l = this.l;
        yield return new DeckAction
        {
            Id = ToggleId, Name = l.DarkMode, Group = l.GroupSystem, Look = Look("sun", "moon", Blue, stateful: true),
            Available = this.CanSetAppearance,
            // Read afresh: what the key showed may be a moment old, and a press must turn the desktop the other way.
            Run = (_, _) => Done(() => this.Set(this.IsDark(fresh: true) == true ? DesktopAppearance.Light : DesktopAppearance.Dark)),
            State = _ => new DeckActionState(this.IsDark() == true),
            Describe = _ => l.DarkMode
        };
        DeckParameter which = new(AppearanceParameter, l.Appearance, DeckParameterKind.Choice, nameof(DesktopAppearance.Dark))
        {
            Choices = () => [new DeckChoice(nameof(DesktopAppearance.Light), l.Light), new DeckChoice(nameof(DesktopAppearance.Dark), l.Dark)]
        };
        yield return new DeckAction
        {
            Id = SetId, Name = l.LightOrDark, Group = l.GroupSystem, Parameters = [which],
            Look = Look("moon", "moon", Blue, stateful: true),
            Available = this.CanSetAppearance,
            Run = (k, _) => Done(() => this.Set(AppearanceOf(k))),
            // Lit while the system is in the appearance the key sets.
            State = k => new DeckActionState(this.IsDark() is { } dark && dark == (AppearanceOf(k) == DesktopAppearance.Dark)),
            Describe = k => AppearanceOf(k) == DesktopAppearance.Light ? l.Light : l.Dark
        };
        yield return new DeckAction
        {
            Id = LockId, Name = l.LockScreen, Group = l.GroupSystem, Look = Look("lock", null, Red),
            Available = () => this.screenLock?.IsSupported == true,
            Run = (_, _) => Done(this.Lock),
            Describe = _ => l.Lock
        };
    }

    bool CanSetAppearance() => this.appearance?.CanSetAppearance == true;

    /// <summary>
    /// Whether the desktop is dark now, read again only once the last reading is a couple of seconds old, or when
    /// <paramref name="fresh"/>.
    /// </summary>
    bool? IsDark(bool fresh = false)
    {
        var now = this.time.GetUtcNow();
        if (this.appearance == null || (!fresh && now - this.readAt < ReadEvery))
            return this.dark;
        this.readAt = now;
        try
        {
            this.dark = this.appearance.IsDark;
        }
        catch (Exception)
        {
            // A system that can't say leaves the key unlit; pressing it still works.
            this.dark = null;
        }
        return this.dark;
    }

    /// <summary>Sets light or dark mode. Throws with the system's sentence when it won't, for the deck to show.</summary>
    void Set(DesktopAppearance value)
    {
        this.appearance!.SetAppearance(value);
        this.dark = value == DesktopAppearance.Dark;
        this.readAt = this.time.GetUtcNow();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void Lock()
    {
        if (this.screenLock?.Lock() != true)
            throw new InvalidOperationException(this.l.CouldntLock);
    }
}
