using Microsoft.Extensions.Logging;
using Tmds.DBus.Protocol;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The watched keys under Wayland, where no app may see keys meant for another: the desktop portal's GlobalShortcuts
/// (GNOME 48 and later, KDE Plasma 6). Each owner is a shortcut of its own, by its owner's name; the desktop binds them,
/// showing its own dialog the first time to confirm the key Notcho suggests or pick another, remembers them by Notcho's
/// app id, and says when one is pressed (Activated) and let go (Deactivated), which is just what push to talk needs.
/// </summary>
/// <remarks>
/// What the portal can't do, and so isn't done: a modifier on its own (right Alt) can't be bound, so only F13 to F19 and
/// shortcuts are offered; Esc and other keys pressed while one is held are never seen (Dictation's Esc doesn't call it
/// off here, and a shortcut typed over its key isn't told apart); and every key pressed anywhere can't be watched, so
/// Draw's showing keys (<see cref="IGlobalKey.WatchAll"/>) is left out. The key Notcho asks for is only a suggestion: the
/// desktop keeps the one it bound, changed in its own settings (<see cref="DesktopTrigger"/> says which it is). Every
/// change to the watched keys makes the session again with all of them, as BindShortcuts binds once per session.
/// </remarks>
sealed class PortalGlobalKeys : IGlobalKey
{
    /// <summary>Changes this close together are bound in one go (Draw's tools are watched one after another).</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly Func<string, string> describe;
    /// <summary>Guards the watched keys, what the desktop bound and which are down.</summary>
    readonly object gate = new();
    readonly Dictionary<string, string> watchers = new();
    readonly Dictionary<string, string> triggers = new();
    readonly HashSet<string> held = [];
    /// <summary>One bind at a time, the last change winning.</summary>
    readonly SemaphoreSlim binding = new(1, 1);
    CancellationTokenSource? pending;
    DBusConnection? connection;
    /// <summary>The session the shortcuts are bound in now; null before the first bind and after the last key goes.</summary>
    volatile string? session;
    /// <summary>The person said no in the desktop's dialog: not trusted until asked again.</summary>
    volatile bool refused;
    bool listening;

    /// <param name="describe">What the desktop's dialog says a shortcut is for, from its owner's name.</param>
    public PortalGlobalKeys(IDispatcher dispatcher, ILogger logger, Func<string, string> describe)
    {
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.describe = describe;
    }

    public event EventHandler<GlobalKeyEventArgs>? Changed;

    public IReadOnlyList<string> Bindings => LinuxKeys.PortalBindings;

    /// <summary>The portal is there (or this wouldn't be in use), unless the person turned down the desktop's dialog.</summary>
    public bool IsTrusted => !this.refused;

    /// <summary>Binds the keys again, so the desktop shows its dialog again.</summary>
    public void RequestTrust()
    {
        this.refused = false;
        this.ScheduleBind();
    }

    public bool CanWatchShortcuts => true;

    public bool DesktopBindsKeys => true;

    public string? DesktopTrigger(string owner)
    {
        lock (this.gate)
            return this.triggers.TryGetValue(owner, out var trigger) && !String.IsNullOrWhiteSpace(trigger) ? trigger : null;
    }

    public IReadOnlyDictionary<string, string> Watched
    {
        get
        {
            lock (this.gate)
                return new Dictionary<string, string>(this.watchers);
        }
    }

    /// <summary>
    /// Kept and bound, even after the person turned the desktop's dialog down (<see cref="IsTrusted"/> says so), so asking
    /// again binds it.
    /// </summary>
    public bool Watch(string owner, string binding)
    {
        var normal = KeyShortcuts.Normalise(binding) ?? (LinuxKeys.PortalBindings.Contains(binding) ? binding : LinuxKeys.PortalBindings[0]);
        lock (this.gate)
        {
            if (this.watchers.TryGetValue(owner, out var was) && was == normal)
                return true;
            this.watchers[owner] = normal;
        }
        this.ScheduleBind();
        return true;
    }

    public void Stop(string owner)
    {
        lock (this.gate)
        {
            if (!this.watchers.Remove(owner))
                return;
            this.held.Remove(owner);
        }
        this.ScheduleBind();
    }

    /// <summary>Binds the watched keys once changes have settled, in place of any bind still waiting.</summary>
    void ScheduleBind()
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref this.pending, next);
        previous?.Cancel();
        _ = this.BindAsync(next.Token);
    }

    async Task BindAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Settle, cancellationToken).ConfigureAwait(false);
            await this.binding.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            var connection = this.connection ??= await InputPortal.ConnectAsync().ConfigureAwait(false);
            await this.ListenAsync(connection).ConfigureAwait(false);
            if (this.session is { } old)
            {
                this.session = null;
                await InputPortal.CloseAsync(connection, old).ConfigureAwait(false);
            }

            List<(string Owner, string? Trigger)> wanted;
            lock (this.gate)
            {
                wanted = this.watchers.Select(w => (w.Key, Trigger(w.Value))).ToList();
                this.triggers.Clear();
                this.held.Clear();
            }
            if (wanted.Count == 0)
                return;

            var made = await this.CreateSessionAsync(connection).ConfigureAwait(false);
            if (made == null)
                return;
            this.session = made;
            var (code, results) = await this.BindShortcutsAsync(connection, made, wanted).ConfigureAwait(false);
            this.refused = code == 1;
            if (code != 0)
            {
                this.logger.LogInformation("The desktop didn't bind Notcho's keys ({Code})", code);
                return;
            }
            if (results.TryGetValue("shortcuts", out var shortcuts))
                this.Remember(shortcuts.Unwrap());
        }
        catch (Exception ex) when (ex is DBusErrorReplyException or DBusConnectionException or InvalidOperationException)
        {
            this.logger.LogWarning(ex, "The desktop portal couldn't bind Notcho's keys");
        }
        finally
        {
            this.binding.Release();
        }
    }

    async Task<string?> CreateSessionAsync(DBusConnection connection)
    {
        var token = InputPortal.Token();
        var sessionToken = InputPortal.Token();
        var (code, results) = await InputPortal.RequestAsync(connection, InputPortal.GlobalShortcuts, "CreateSession", "a{sv}", token, (ref w) =>
        {
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("session_handle_token");
            w.WriteVariantString(sessionToken);
            w.WriteDictionaryEnd(options);
        }).ConfigureAwait(false);
        if (code != 0 || !results.TryGetValue("session_handle", out var handle))
        {
            this.logger.LogWarning("The desktop portal made no shortcuts session ({Code})", code);
            return null;
        }
        // Given as a string by some portals and an object path by others.
        var value = handle.Unwrap();
        return value.Type == VariantValueType.ObjectPath ? value.GetObjectPathAsString() : value.GetString();
    }

    Task<(uint Code, Dictionary<string, VariantValue> Results)> BindShortcutsAsync(DBusConnection connection, string session, List<(string Owner, string? Trigger)> wanted)
    {
        var token = InputPortal.Token();
        var shortcuts = wanted.Select(w => (w.Owner, Description: this.describe(w.Owner), w.Trigger)).ToList();
        return InputPortal.RequestAsync(connection, InputPortal.GlobalShortcuts, "BindShortcuts", "oa(sa{sv})sa{sv}", token, (ref w) =>
        {
            w.WriteObjectPath(session);
            var array = w.WriteArrayStart(DBusType.Struct);
            foreach (var (owner, description, trigger) in shortcuts)
            {
                w.WriteStructureStart();
                w.WriteString(owner);
                var properties = w.WriteDictionaryStart();
                w.WriteDictionaryEntryStart();
                w.WriteString("description");
                w.WriteVariantString(description);
                if (trigger != null)
                {
                    w.WriteDictionaryEntryStart();
                    w.WriteString("preferred_trigger");
                    w.WriteVariantString(trigger);
                }
                w.WriteDictionaryEnd(properties);
            }
            w.WriteArrayEnd(array);
            // No parent window: the notch is no window the desktop would put a dialog over.
            w.WriteString("");
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEnd(options);
        });
    }

    /// <summary>What the desktop bound each shortcut to, as it describes it, from an a(sa{sv}).</summary>
    void Remember(VariantValue shortcuts)
    {
        var bound = Enumerable.Range(0, shortcuts.Count)
            .Select(shortcuts.GetItem)
            .Select(s => (Id: s.GetItem(0).GetString(), Properties: s.GetItem(1).GetDictionary<string, VariantValue>()))
            .Select(s => (s.Id, Trigger: s.Properties.TryGetValue("trigger_description", out var t) ? t.Unwrap().GetString() : null))
            .ToList();
        lock (this.gate)
        {
            foreach (var (id, trigger) in bound.Where(b => this.watchers.ContainsKey(b.Id)))
                this.triggers[id] = trigger ?? "";
        }
    }

    /// <summary>The desktop's signals for every session of this connection, listened for once; only the current session's count.</summary>
    async Task ListenAsync(DBusConnection connection)
    {
        if (this.listening)
            return;
        this.listening = true;
        await this.WatchAsync(connection, "Activated", (s, id) => this.Pressed(s, id, true)).ConfigureAwait(false);
        await this.WatchAsync(connection, "Deactivated", (s, id) => this.Pressed(s, id, false)).ConfigureAwait(false);
        await connection.WatchSignalAsync(
            InputPortal.Service, InputPortal.Path, InputPortal.GlobalShortcuts, "ShortcutsChanged",
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                var session = reader.ReadObjectPathAsString();
                var bound = new List<(string Id, string? Trigger)>();
                var end = reader.ReadArrayStart(DBusType.Struct);
                while (reader.HasNext(end))
                {
                    reader.AlignStruct();
                    var id = reader.ReadString();
                    var properties = reader.ReadDictionaryOfStringToVariantValue();
                    bound.Add((id, properties.TryGetValue("trigger_description", out var t) ? t.Unwrap().GetString() : null));
                }
                return (session, bound);
            },
            (Notification<(string Session, List<(string Id, string? Trigger)> Bound)> n) =>
            {
                if (!n.HasValue || n.Value.Session != this.session)
                    return;
                lock (this.gate)
                {
                    foreach (var (id, trigger) in n.Value.Bound.Where(b => this.watchers.ContainsKey(b.Id)))
                        this.triggers[id] = trigger ?? "";
                }
            },
            ObserverFlags.None,
            emitOnCapturedContext: false
        ).ConfigureAwait(false);
    }

    ValueTask<IDisposable> WatchAsync(DBusConnection connection, string member, Action<string, string> handle)
        => connection.WatchSignalAsync(
            InputPortal.Service, InputPortal.Path, InputPortal.GlobalShortcuts, member,
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                return (reader.ReadObjectPathAsString(), reader.ReadString());
            },
            (Notification<(string Session, string Id)> n) =>
            {
                if (n.HasValue)
                    handle(n.Value.Session, n.Value.Id);
            },
            ObserverFlags.None,
            emitOnCapturedContext: false
        );

    /// <summary>A shortcut went down or up: its owner's key, once (a desktop may say so again while it's held).</summary>
    void Pressed(string session, string owner, bool down)
    {
        if (session != this.session)
            return;
        lock (this.gate)
        {
            if (!this.watchers.ContainsKey(owner))
                return;
            var changed = down ? this.held.Add(owner) : this.held.Remove(owner);
            if (!changed)
                return;
        }
        this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, down ? GlobalKeyEvent.Down : GlobalKeyEvent.Up)));
    }

    /// <summary>
    /// The trigger the desktop is asked for. A key held on its own (F13 to F19) is named by the keysym the layout really puts
    /// on that key, as today's keymaps have XF86Tools and XF86Launch5 to 9 there and the desktop binds nothing to an F13 no
    /// key has; a shortcut is named as it is.
    /// </summary>
    static string? Trigger(string binding)
    {
        var trigger = LinuxKeys.PortalTrigger(binding);
        var held = trigger != null && KeyShortcuts.Parse(binding) == null ? LinuxKeys.Code(binding) : null;
        return held is { } code ? X11Typing.KeysymName(code) ?? trigger : trigger;
    }
}
