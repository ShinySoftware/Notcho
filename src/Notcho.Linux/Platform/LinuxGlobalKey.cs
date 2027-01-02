using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The watched keys (Dictation's, Capture's, the Assistant's voice, Draw's tools, Snap's shortcuts), anywhere, through
/// whichever way the session has: XRecord on X11 (<see cref="X11GlobalKeys"/>, every key, as on the other heads) or the
/// desktop portal's GlobalShortcuts under Wayland (<see cref="PortalGlobalKeys"/>, the shortcuts the desktop binds). Picked
/// once, as the app starts (<see cref="Detect"/>); where neither is there (a wlroots desktop, GNOME before 48, X11
/// without XRecord) none is registered, so every feature that needs a global key hides as it did before.
/// </summary>
/// <remarks>
/// Not a [Singleton], as that would register it everywhere: MauiProgram registers it only when <see cref="Detect"/>
/// finds a way.
/// </remarks>
sealed class LinuxGlobalKey : IGlobalKey, IDisposable
{
    static readonly LinuxGlobalKeyLocalized L = new(Strings.For<LinuxGlobalKey>());

    readonly IGlobalKey backend;
    /// <summary>What each owner's key does, as its feature said (<see cref="Describe"/>), for the desktop's dialog.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> descriptions = new();

    public LinuxGlobalKey(LinuxInputBackend kind, IDispatcher dispatcher, ILogger<LinuxGlobalKey> logger)
    {
        this.Backend = kind;
        this.backend = kind == LinuxInputBackend.X11
            ? new X11GlobalKeys(dispatcher, logger)
            : new PortalGlobalKeys(dispatcher, logger, owner => L.ShortcutDescriptionFormat(this.descriptions.TryGetValue(owner, out var said) ? said : owner));
    }

    public void Describe(string owner, string description) => this.descriptions[owner] = description;

    /// <summary>The way keys are seen in this session.</summary>
    public LinuxInputBackend Backend { get; }

    /// <summary>
    /// The way this session can see keys pressed in other apps, or <see cref="LinuxInputBackend.None"/>: X11 with the
    /// XRecord extension and libXtst, or a desktop portal with GlobalShortcuts.
    /// </summary>
    public static LinuxInputBackend Detect()
    {
        var kind = LinuxKeys.Backend(
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
            Environment.GetEnvironmentVariable("DISPLAY"));
        return kind switch
        {
            LinuxInputBackend.X11 when Xlib.HasRecord() => LinuxInputBackend.X11,
            LinuxInputBackend.Portal when InputPortal.Version(InputPortal.GlobalShortcuts) != null => LinuxInputBackend.Portal,
            _ => LinuxInputBackend.None
        };
    }

    public event EventHandler<GlobalKeyEventArgs>? Changed
    {
        add => this.backend.Changed += value;
        remove => this.backend.Changed -= value;
    }

    public event EventHandler<KeyStroke>? Typed
    {
        add => this.backend.Typed += value;
        remove => this.backend.Typed -= value;
    }

    public IReadOnlyList<string> Bindings => this.backend.Bindings;

    public bool IsTrusted => this.backend.IsTrusted;

    public void RequestTrust() => this.backend.RequestTrust();

    public bool Watch(string owner, string binding) => this.backend.Watch(owner, binding);

    public bool CanWatchShortcuts => this.backend.CanWatchShortcuts;

    public bool DesktopBindsKeys => this.backend.DesktopBindsKeys;

    public string? DesktopTrigger(string owner) => this.backend.DesktopTrigger(owner);

    public void Stop(string owner) => this.backend.Stop(owner);

    public IReadOnlyDictionary<string, string> Watched => this.backend.Watched;

    /// <summary>Every key, on X11; the portal can't (see <see cref="PortalGlobalKeys"/>), and says so by its default.</summary>
    public bool WatchAll(string owner) => this.backend.WatchAll(owner);

    public void StopAll(string owner) => this.backend.StopAll(owner);

    public void Dispose() => (this.backend as IDisposable)?.Dispose();
}
