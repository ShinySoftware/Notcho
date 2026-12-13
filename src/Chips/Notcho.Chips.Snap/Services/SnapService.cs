using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Snapping windows: the window in front (or one dragged) moved to a layout on its display through the head's
/// <see cref="IWindowSnapper"/>, from the tab's tiles, a deck key, each layout's shortcut, or letting go of a dragged window
/// at a display's edge or corner. Each window's place before it was first snapped is remembered, for Restore. The
/// shortcuts are owners of their own with <see cref="IGlobalKey"/> (<c>Snap.&lt;layout&gt;</c>), watched through its one
/// tap or hook, and never one another feature has.
/// </summary>
[Singleton]
public sealed class SnapService : IChipLifecycle
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Snap";
    const string OwnerPrefix = "Snap.";

    /// <summary>The modifiers Settings offers for every shortcut at once.</summary>
    public static readonly IReadOnlyList<KeyStrokeModifiers> ModifierChoices =
    [
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Option,
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Command,
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Shift,
        KeyStrokeModifiers.Option | KeyStrokeModifiers.Command
    ];

    readonly IWindowSnapper? snapper;
    readonly IGlobalKey? key;
    readonly SnapSettings settings;
    readonly ILogger logger;
    readonly SnapMemory memory = new();
    /// <summary>The owners watched now, so a shortcut turned off or changed has its key let go.</summary>
    readonly HashSet<string> watching = [];
    /// <summary>The frame the preview shows now, so a drag that stays in one zone doesn't ask for it again and again.</summary>
    Rect? previewing;
    bool started;

    public SnapService(IEnumerable<IWindowSnapper> snappers, IEnumerable<IGlobalKey> keys, SnapSettings settings, ILogger<SnapService> logger)
    {
        this.snapper = snappers.FirstOrDefault();
        this.key = keys.FirstOrDefault();
        this.settings = settings;
        this.logger = logger;
    }

    /// <summary>A layout's owner with <see cref="IGlobalKey"/>.</summary>
    public static string KeyOwner(SnapLayout layout) => OwnerPrefix + layout;

    /// <summary>The head can move other apps' windows (macOS, Windows).</summary>
    public bool IsSupported => this.snapper != null;

    /// <summary>The system lets Notcho move other apps' windows (Accessibility on a Mac).</summary>
    public bool IsTrusted => this.snapper?.IsTrusted == true;

    /// <summary>Asks for Accessibility, which both moving windows and the shortcuts need on a Mac.</summary>
    public void RequestTrust() => this.snapper?.RequestTrust();

    /// <summary>A setting changed, or a window was snapped: the tab and Settings show it again. On the main thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || this.snapper == null)
            return Task.CompletedTask;
        this.started = true;
        this.key?.Changed += (_, e) => this.OnKey(e);
        this.snapper.Dragging += (_, e) => this.OnDragging(e);
        this.snapper.Dropped += (_, e) => this.OnDropped(e);
        this.settings.Changed += (_, name) => this.SettingChanged(name);
        this.Follow();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        foreach (var owner in this.watching)
            this.key?.Stop(owner);
        this.watching.Clear();
        this.snapper?.StopDrags();
        this.snapper?.Preview(null);
        this.IsFollowingDrags = false;
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------
    // Snapping
    // ---------------------------------------------------------------------------------------------

    /// <summary>The window a tile or key snaps: the front window of another app, the one in front before the notch opened.</summary>
    public SnapWindow? FrontWindow() => this.snapper?.FrontWindow();

    /// <summary>The display most of a window is on, or null with none.</summary>
    public SnapDisplay? DisplayOf(SnapWindow window)
    {
        var displays = this.snapper?.Displays() ?? [];
        var index = SnapGeometry.DisplayOf(window.Frame, displays.Select(d => d.Frame).ToList());
        return index >= 0 ? displays[index] : null;
    }

    /// <summary>There's more than one display, so a window can move to another.</summary>
    public bool HasOtherDisplays => (this.snapper?.Displays().Count ?? 0) > 1;

    /// <summary>A window has a place to go back to: it was snapped, and not restored since.</summary>
    public bool CanRestore(SnapWindow window) => this.memory.Before(window.Id) != null;

    /// <summary>Snaps the window in front to a layout. False when there's none, or it couldn't be moved.</summary>
    public bool Snap(SnapLayout layout) => this.FrontWindow() is { } window && this.Snap(layout, window);

    /// <summary>
    /// Snaps a window to a layout on a display: the one most of it is on unless another is given (where a drag was let
    /// go). Its place now is remembered first, for Restore, unless it's still where it was last snapped to. False when it
    /// couldn't be moved (nothing to restore to, no other display, not allowed, or the window refused).
    /// </summary>
    public bool Snap(SnapLayout layout, SnapWindow window, int? on = null)
    {
        if (this.snapper == null || !this.snapper.IsTrusted)
            return false;
        var displays = this.snapper.Displays();
        var target = this.Target(layout, window, displays, on);
        if (target is not { } frame)
            return false;
        var got = this.snapper.Move(window, frame);
        if (got is not { } placed)
        {
            this.logger.LogInformation("Snap: {App}'s window couldn't be moved", window.App);
            return false;
        }
        if (layout == SnapLayout.Restore)
            this.memory.Forget(window.Id);
        else
            this.memory.Snapped(window.Id, window.Frame, placed);
        this.Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Where a layout puts a window, among the displays there are; null when it goes nowhere.</summary>
    internal Rect? Target(SnapLayout layout, SnapWindow window, IReadOnlyList<SnapDisplay> displays, int? on = null)
    {
        if (displays.Count == 0)
            return null;
        var index = on is { } given && given >= 0 && given < displays.Count
            ? given
            : SnapGeometry.DisplayOf(window.Frame, displays.Select(d => d.Frame).ToList());
        var display = displays[index];
        switch (layout)
        {
            case SnapLayout.Restore:
                return this.memory.Before(window.Id);
            case SnapLayout.NextDisplay:
            case SnapLayout.PreviousDisplay:
                if (displays.Count < 2)
                    return null;
                var to = displays[SnapGeometry.Step(index, displays.Count, layout == SnapLayout.NextDisplay ? 1 : -1)];
                return SnapGeometry.ToDisplay(window.Frame, display.Usable, this.Gap(display), to.Usable, this.Gap(to));
            default:
                return SnapGeometry.Frame(layout, display.Usable, this.Gap(display), window.Frame.Size);
        }
    }

    /// <summary>The room between windows on a display, in its own units.</summary>
    double Gap(SnapDisplay display) => this.settings.SnapGap * display.Scale;

    /// <summary>The room between windows, in points.</summary>
    public double GapPoints => this.settings.SnapGap;

    public void SetGap(double points) => this.settings.SnapGap = points;

    // ---------------------------------------------------------------------------------------------
    // Dragging
    // ---------------------------------------------------------------------------------------------

    /// <summary>The key held to drag a window from anywhere in it.</summary>
    public SnapDragKey DragKey => this.settings.DragKey;

    public void SetDragKey(SnapDragKey key) => this.settings.DragKey = key;

    /// <summary>Windows dragged by their title bars snap too, as Settings has it (and the head can follow them).</summary>
    public bool TitleBarsOn => this.settings.SnapTitleBars && this.CanFollowTitleBars;

    public void SetTitleBars(bool on) => this.settings.SnapTitleBars = on;

    /// <summary>The head can follow windows dragged by their title bars (macOS; Windows has its own Snap for that).</summary>
    public bool CanFollowTitleBars => this.snapper?.CanFollowTitleBars == true;

    /// <summary>Drags are being followed now, as Settings wants (on a Mac, once Accessibility allows it).</summary>
    public bool IsFollowingDrags { get; private set; }

    /// <summary>Settings wants drags followed: a key to drag with, or title bars.</summary>
    public bool WantsDrags => this.DragKey != SnapDragKey.Off || this.TitleBarsOn;

    /// <summary>
    /// Where letting go of a dragged window now would snap it: the display the pointer is on, the layout for the edge or
    /// corner it's at, and the frame it would have there; null away from the edges.
    /// </summary>
    internal (int Display, SnapLayout Layout, Rect Frame)? DropTarget(SnapDrag drag, IReadOnlyList<SnapDisplay> displays)
    {
        var index = SnapGeometry.DisplayAt(drag.Pointer, displays.Select(d => d.Frame).ToList());
        if (index < 0)
            return null;
        var display = displays[index];
        var zone = SnapGeometry.DropZone(drag.Pointer, display.Frame, SnapGeometry.EdgeZone * display.Scale, SnapGeometry.CornerZone * display.Scale);
        if (zone is not { } layout || SnapGeometry.Frame(layout, display.Usable, this.Gap(display), drag.Window.Frame.Size) is not { } frame)
            return null;
        return (index, layout, frame);
    }

    void OnDragging(SnapDrag drag)
    {
        if (this.snapper == null)
            return;
        var frame = this.DropTarget(drag, this.snapper.Displays())?.Frame;
        if (frame == this.previewing)
            return;
        this.previewing = frame;
        this.snapper.Preview(frame);
    }

    void OnDropped(SnapDrag drag)
    {
        if (this.snapper == null)
            return;
        this.previewing = null;
        this.snapper.Preview(null);
        if (this.DropTarget(drag, this.snapper.Displays()) is { } target)
            this.Snap(target.Layout, drag.Window, target.Display);
    }

    /// <summary>Drags followed as Settings has them, or not at all.</summary>
    void FollowDrags()
    {
        if (this.snapper == null || !this.started)
            return;
        if (this.WantsDrags)
        {
            this.IsFollowingDrags = this.snapper.FollowDrags(this.DragKey, this.TitleBarsOn);
            if (!this.IsFollowingDrags)
                this.logger.LogInformation("Snap: drags can't be followed yet");
            return;
        }
        this.snapper.StopDrags();
        this.IsFollowingDrags = false;
    }

    // ---------------------------------------------------------------------------------------------
    // Shortcuts
    // ---------------------------------------------------------------------------------------------

    /// <summary>The head can watch shortcuts in other apps.</summary>
    public bool HasKeys => this.key?.CanWatchShortcuts == true;

    /// <summary>The shortcuts are turned on.</summary>
    public bool KeysOn => this.settings.SnapKeysOn;

    public void SetKeysOn(bool on) => this.settings.SnapKeysOn = on;

    /// <summary>The system lets Notcho see keys pressed in other apps (Accessibility on a Mac).</summary>
    public bool KeysTrusted => this.key?.IsTrusted == true;

    /// <summary>The shortcuts are watched now: on, and allowed.</summary>
    public bool IsWatchingKeys => this.watching.Count > 0;

    /// <summary>A layout's shortcut, or null for none.</summary>
    public KeyStroke? ShortcutFor(SnapLayout layout) => this.settings.Shortcuts[layout];

    /// <summary>Gives a layout a shortcut, or none with null; it stays so across restarts.</summary>
    public void SetShortcut(SnapLayout layout, KeyStroke? shortcut)
    {
        var all = this.settings.Shortcuts.ToDictionary(p => p.Key, p => p.Value);
        all[layout] = shortcut;
        this.settings.Shortcuts = all;
    }

    /// <summary>The modifiers the shortcuts are pressed with: the first layout's that has one, or the default.</summary>
    public KeyStrokeModifiers Modifiers
        => this.settings.Shortcuts.Values.OfType<KeyStroke>().Select(s => s.Modifiers).DefaultIfEmpty(SnapSettings.DefaultModifiers).First();

    /// <summary>Every shortcut pressed with other modifiers from now, each keeping its key.</summary>
    public void SetModifiers(KeyStrokeModifiers modifiers)
        => this.settings.Shortcuts = this.settings.Shortcuts.ToDictionary(p => p.Key, p => p.Value is { } s ? s with { Modifiers = modifiers } : null);

    /// <summary>
    /// The shortcuts a layout can't have, as bindings: another layout's, and any another feature watches now. Settings
    /// offers only the rest.
    /// </summary>
    public IReadOnlySet<string> TakenFrom(SnapLayout layout)
        => Taken(layout, this.settings.Shortcuts, this.key?.Watched ?? new Dictionary<string, string>());

    /// <summary>The rule behind <see cref="TakenFrom"/>, given every layout's shortcut and what's watched now.</summary>
    internal static IReadOnlySet<string> Taken(SnapLayout layout, IReadOnlyDictionary<SnapLayout, KeyStroke?> shortcuts, IReadOnlyDictionary<string, string> watched)
    {
        var mine = shortcuts.Where(p => p.Key != layout).Select(p => p.Value).OfType<KeyStroke>().Select(KeyShortcuts.Format);
        return mine.Concat(Others(watched)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The shortcuts other features watch now, written the one way.</summary>
    static IEnumerable<string> Others(IReadOnlyDictionary<string, string> watched)
        => watched.Where(w => !w.Key.StartsWith(OwnerPrefix, StringComparison.Ordinal)).Select(w => KeyShortcuts.Normalise(w.Value)).OfType<string>();

    /// <summary>
    /// Each layout's shortcut watched while the shortcuts are on, as long as no other feature has it, and every other let
    /// go. Public so Settings can try again once Accessibility may have been allowed.
    /// </summary>
    public void Follow()
    {
        this.FollowDrags();
        if (this.key == null || !this.started)
            return;
        var others = Others(this.key.Watched).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> wanted = this.KeysOn && this.HasKeys
            ? this.settings.Shortcuts
                .Where(p => p.Value != null)
                .Select(p => (Owner: KeyOwner(p.Key), Binding: KeyShortcuts.Format(p.Value!)))
                .Where(p => !others.Contains(p.Binding))
                .ToDictionary(p => p.Owner, p => p.Binding)
            : [];
        foreach (var owner in this.watching.Where(o => !wanted.ContainsKey(o)).ToList())
        {
            this.key.Stop(owner);
            this.watching.Remove(owner);
        }
        foreach (var (owner, binding) in wanted)
        {
            if (this.key.Watch(owner, binding))
                this.watching.Add(owner);
            else
                this.logger.LogInformation("Snap: {Owner}'s shortcut isn't allowed yet", owner);
        }
    }

    void OnKey(GlobalKeyEventArgs e)
    {
        if (e.Event != GlobalKeyEvent.Down || !this.watching.Contains(e.Owner))
            return;
        if (Enum.TryParse<SnapLayout>(e.Owner[OwnerPrefix.Length..], out var layout))
            this.Snap(layout);
    }

    void SettingChanged(string name)
    {
        switch (name)
        {
            case nameof(SnapSettings.SnapKeysOn):
            case nameof(SnapSettings.SnapKeys):
            case nameof(SnapSettings.SnapDragKey):
            case nameof(SnapSettings.SnapTitleBars):
                this.Follow();
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(SnapSettings.SnapGap):
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
        }
    }
}

/// <summary>
/// Where each window was before it was snapped, so Restore can put it back: kept for a window's first snap, and taken
/// again only once it's been moved by hand since its last one. Only the latest windows are remembered; nothing is stored.
/// </summary>
sealed class SnapMemory
{
    /// <summary>How many windows are remembered: the oldest is forgotten past this.</summary>
    const int Most = 64;

    /// <summary>A window counts as still where it was snapped this close to it, as a window can settle a unit or two off.</summary>
    const double Settle = 4;

    readonly Dictionary<string, (Rect Before, Rect Snapped)> windows = [];
    readonly List<string> order = [];

    /// <summary>The place a window had before it was snapped, or null when it hasn't been (or has been restored since).</summary>
    public Rect? Before(string id) => this.windows.TryGetValue(id, out var entry) ? entry.Before : null;

    /// <summary>
    /// A window was snapped from <paramref name="was"/> to <paramref name="now"/>. Its place before stays the one it had
    /// before its first snap, unless it was moved by hand since the last one: then where it was moved to is its new place.
    /// </summary>
    public void Snapped(string id, Rect was, Rect now)
    {
        var before = this.windows.TryGetValue(id, out var entry) && SnapGeometry.Near(entry.Snapped, was, Settle) ? entry.Before : was;
        this.windows[id] = (before, now);
        this.order.Remove(id);
        this.order.Add(id);
        if (this.order.Count > Most)
        {
            this.windows.Remove(this.order[0]);
            this.order.RemoveAt(0);
        }
    }

    /// <summary>A window was put back: it has nothing to go back to until it's snapped again.</summary>
    public void Forget(string id)
    {
        this.windows.Remove(id);
        this.order.Remove(id);
    }
}
