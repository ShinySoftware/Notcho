using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Tmds.DBus.Protocol;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The keyboard and mouse taken under Wayland, for the Keyboard and Mouse feature, through the desktop portal's
/// InputCapture: Notcho puts pointer barriers on the stretches of its edges another computer is beyond
/// (<see cref="IInputCapture.WatchEdges"/>), and the desktop stops the pointer there and captures everything once it's
/// pushed against one (<c>Activated</c>), handing it over as an EIS stream that libei reads (<see cref="Libei"/>). The
/// desktop asks the person in its own dialog as watching first starts (once a run: the portal keeps no token).
/// </summary>
/// <remarks>
/// Wayland tells no app where the pointer is, so <see cref="IInputCapture.PointerMoved"/> is raised only at a barrier: as
/// it's activated, then for every move while it's held there and the feature hasn't started yet (how hard it's pushed).
/// A pull back inward, or a pause, lets it go again, so a push that doesn't cross holds the pointer only for a moment.
/// <see cref="Start"/> takes over an activation, and is refused at any other time (<see cref="StartsOnlyAtEdges"/>). The
/// hard limit is kept on the reading thread, as the other heads keep theirs off the main thread. The person's own input
/// can't be watched (nothing under Wayland sees another app's input), so a computer being driven can't be taken back by
/// touching it.
/// </remarks>
sealed class PortalInputCapture : IInputCapture, IDisposable
{
    const string InputCapture = "org.freedesktop.portal.InputCapture";
    const uint KeyboardCapability = 1;
    const uint PointerCapability = 2;
    /// <summary>A held push with nothing more for this long is let go of.</summary>
    const long LetGoAfter = 400;
    /// <summary>Pulling back this far inward from a barrier lets the pointer go.</summary>
    const double PullBack = 6;
    const int BtnLeft = 0x110;

    readonly ILogger logger;
    readonly Lock gate = new();
    readonly SemaphoreSlim configuring = new(1, 1);
    DBusConnection? connection;
    string? session;
    uint zoneSet;
    List<IDisposable> watches = [];
    IReadOnlyList<KvmBarrier> edges = [];
    Dictionary<uint, KvmBarrier> barriers = [];
    bool watching;
    bool enabled;
    /// <summary>The edges the session's barriers were last set for, while <see cref="barriersSet"/>.</summary>
    IReadOnlyList<KvmBarrier> setEdges = [];
    bool barriersSet;
    Thread? reader;
    volatile bool stopping;
    IntPtr ei;

    // What's going on now; under the gate.
    uint? activation;
    Point cursor;
    KvmEdge activeEdge;
    bool capturing;
    long lastPush;
    double inward;
    long deadline;

    public PortalInputCapture(ILogger<PortalInputCapture> logger) => this.logger = logger;

    /// <summary>The session has the portal's InputCapture and libei is installed.</summary>
    public static bool Detect() => InputPortal.Version(InputCapture) != null && Libei.IsThere();

    public bool IsSupported => true;

    /// <summary>Nothing to allow beforehand: the desktop asks in its own dialog as watching starts.</summary>
    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public bool StartsOnlyAtEdges => true;

    public event Action<PointerMove>? PointerMoved;
    /// <summary>Never raised: see <see cref="WatchOwnInput"/>.</summary>
    public event Action? OwnInput
    {
        add { }
        remove { }
    }
    public event Action<CapturedInput>? Captured;
    public event EventHandler? Ended;

    public bool IsCapturing
    {
        get
        {
            lock (this.gate)
                return this.capturing;
        }
    }

    public bool WatchPointer(bool on)
    {
        lock (this.gate)
            this.watching = on;
        _ = Task.Run(this.ConfigureAsync);
        return true;
    }

    public void WatchEdges(IReadOnlyList<KvmBarrier> edges)
    {
        lock (this.gate)
            this.edges = edges;
        _ = Task.Run(this.ConfigureAsync);
    }

    /// <summary>Wayland shows no app another's input.</summary>
    public bool WatchOwnInput(bool on) => false;

    public bool Start(TimeSpan limit)
    {
        lock (this.gate)
        {
            if (this.activation == null)
                return false;
            this.capturing = true;
            this.deadline = Environment.TickCount64 + (long)limit.TotalMilliseconds;
            return true;
        }
    }

    public void Extend(TimeSpan limit)
    {
        lock (this.gate)
            this.deadline = Environment.TickCount64 + (long)limit.TotalMilliseconds;
    }

    public void Stop(Point? pointer = null) => this.Release(pointer, ended: false);

    /// <summary>
    /// Lets go of the activation, with the pointer put back at <paramref name="pointer"/> or just inside the barrier it was
    /// stopped at; <paramref name="ended"/> says so to the feature, as the limit passing does.
    /// </summary>
    void Release(Point? pointer, bool ended)
    {
        uint id;
        Point at;
        bool wasCapturing;
        lock (this.gate)
        {
            if (this.activation is not { } active)
                return;
            id = active;
            at = pointer ?? Inside(this.cursor, this.activeEdge);
            wasCapturing = this.capturing;
            this.activation = null;
            this.capturing = false;
        }
        _ = Task.Run(() => this.CallAsync("Release", (ref w) =>
        {
            w.WriteDictionaryEntryStart();
            w.WriteString("activation_id");
            w.WriteVariantUInt32(id);
            w.WriteDictionaryEntryStart();
            w.WriteString("cursor_position");
            w.WriteVariant(VariantValue.Struct(VariantValue.Double(at.X), VariantValue.Double(at.Y)));
        }));
        if (ended && wasCapturing)
            this.Ended?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A point a pixel inside the edge a barrier is on, so letting go doesn't land on it again.</summary>
    static Point Inside(Point at, KvmEdge edge) => edge switch
    {
        KvmEdge.Right => new Point(at.X - 2, at.Y),
        KvmEdge.Left => new Point(at.X + 1, at.Y),
        KvmEdge.Bottom => new Point(at.X, at.Y - 2),
        _ => new Point(at.X, at.Y + 1)
    };

    // ---------------------------------------------------------------------------------------------
    // The session
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Brings the session in line with what's wanted: started (the dialog) once there's something to watch, its barriers
    /// set and enabled while watching with edges, disabled otherwise. One at a time.
    /// </summary>
    async Task ConfigureAsync()
    {
        await this.configuring.WaitAsync().ConfigureAwait(false);
        try
        {
            bool want;
            IReadOnlyList<KvmBarrier> edges;
            lock (this.gate)
            {
                want = this.watching && this.edges.Count > 0;
                edges = this.edges;
            }
            if (!want)
            {
                this.Release(null, ended: true);
                if (this.enabled && this.session != null)
                    await this.CallAsync("Disable", null).ConfigureAwait(false);
                this.enabled = false;
                return;
            }
            if (this.session == null && !await this.CreateSessionAsync().ConfigureAwait(false))
                return;
            // Barriers are taken only while the session is off (GNOME refuses them once it's enabled), so it's turned
            // off for new ones and on again after; the same edges as before are left as they are.
            if (!this.barriersSet || !edges.SequenceEqual(this.setEdges))
            {
                if (this.enabled)
                {
                    this.Release(null, ended: true);
                    await this.CallAsync("Disable", null).ConfigureAwait(false);
                    this.enabled = false;
                }
                if (!await this.SetBarriersAsync(edges).ConfigureAwait(false))
                    return;
                this.setEdges = edges;
                this.barriersSet = true;
            }
            if (this.ei == IntPtr.Zero)
                await this.ConnectToEisAsync().ConfigureAwait(false);
            if (!this.enabled)
            {
                await this.CallAsync("Enable", null).ConfigureAwait(false);
                this.enabled = true;
            }
        }
        catch (Exception ex) when (ex is DBusErrorReplyException or DBusConnectionException)
        {
            this.logger.LogWarning(ex, "The desktop's input capture couldn't be set up");
        }
        finally
        {
            this.configuring.Release();
        }
    }

    async Task<bool> CreateSessionAsync()
    {
        var connection = this.connection ??= await InputPortal.ConnectAsync().ConfigureAwait(false);
        var token = InputPortal.Token();
        var sessionToken = InputPortal.Token();
        var (code, results) = await InputPortal.RequestAsync(connection, InputCapture, "CreateSession", "sa{sv}", token, (ref w) =>
        {
            w.WriteString("");
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("session_handle_token");
            w.WriteVariantString(sessionToken);
            w.WriteDictionaryEntryStart();
            w.WriteString("capabilities");
            w.WriteVariantUInt32(KeyboardCapability | PointerCapability);
            w.WriteDictionaryEnd(options);
        }).ConfigureAwait(false);
        if (code != 0 || !results.TryGetValue("session_handle", out var handle))
        {
            this.logger.LogInformation("The desktop didn't let Notcho capture input ({Code})", code);
            return false;
        }
        var value = handle.Unwrap();
        var session = value.Type == VariantValueType.ObjectPath ? value.GetObjectPathAsString() : value.GetString();
        this.watches =
        [
            await this.WatchAsync(connection, "Activated", this.OnActivated).ConfigureAwait(false),
            await this.WatchAsync(connection, "Deactivated", (_, _) => this.OnDeactivated()).ConfigureAwait(false),
            await this.WatchAsync(connection, "Disabled", (_, _) => this.OnDisabled()).ConfigureAwait(false),
            await this.WatchAsync(connection, "ZonesChanged", (_, _) =>
            {
                this.barriersSet = false;
                _ = Task.Run(this.ConfigureAsync);
            }).ConfigureAwait(false),
            await connection.WatchSignalAsync(InputPortal.Service, session, InputPortal.Session, "Closed",
                (Notification _) => this.OnClosed(), ObserverFlags.None, emitOnCapturedContext: false).ConfigureAwait(false)
        ];
        this.session = session;
        return true;
    }

    /// <summary>A signal of InputCapture's for this session: its options, the session told apart by its path.</summary>
    ValueTask<IDisposable> WatchAsync(DBusConnection connection, string signal, Action<string, Dictionary<string, VariantValue>> handle)
        => connection.WatchSignalAsync(
            InputPortal.Service, InputPortal.Path, InputCapture, signal,
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                var session = reader.ReadObjectPathAsString();
                return (session, reader.ReadDictionaryOfStringToVariantValue());
            },
            (Notification<(string Session, Dictionary<string, VariantValue> Options)> n) =>
            {
                if (n.HasValue && n.Value.Session == this.session)
                    handle(n.Value.Session, n.Value.Options);
            },
            ObserverFlags.None,
            emitOnCapturedContext: false);

    /// <summary>The zones (the desktop's displays) asked for afresh, and a barrier for each edge stretch that's on one.</summary>
    async Task<bool> SetBarriersAsync(IReadOnlyList<KvmBarrier> edges)
    {
        var connection = this.connection!;
        var token = InputPortal.Token();
        var (code, results) = await InputPortal.RequestAsync(connection, InputCapture, "GetZones", "oa{sv}", token, (ref w) =>
        {
            w.WriteObjectPath(this.session!);
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEnd(options);
        }).ConfigureAwait(false);
        if (code != 0)
            return false;
        this.zoneSet = results.TryGetValue("zone_set", out var set) ? set.Unwrap().GetUInt32() : 0;
        var zones = results.TryGetValue("zones", out var z) ? ReadZones(z.Unwrap()) : [];

        var numbered = edges.Select((e, i) => (Id: (uint)i + 1, Edge: e)).ToDictionary(e => e.Id, e => e.Edge);
        lock (this.gate)
            this.barriers = numbered;
        token = InputPortal.Token();
        (code, results) = await InputPortal.RequestAsync(connection, InputCapture, "SetPointerBarriers", "oa{sv}aa{sv}u", token, (ref w) =>
        {
            w.WriteObjectPath(this.session!);
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEnd(options);
            var list = w.WriteArrayStart(DBusType.Array);
            foreach (var (id, edge) in numbered)
            {
                var barrier = w.WriteDictionaryStart();
                w.WriteDictionaryEntryStart();
                w.WriteString("barrier_id");
                w.WriteVariantUInt32(id);
                w.WriteDictionaryEntryStart();
                w.WriteString("position");
                w.WriteVariant(VariantValue.Struct(
                    VariantValue.Int32((int)edge.From.X), VariantValue.Int32((int)edge.From.Y),
                    VariantValue.Int32((int)edge.To.X), VariantValue.Int32((int)edge.To.Y)));
                w.WriteDictionaryEnd(barrier);
            }
            w.WriteArrayEnd(list);
            w.WriteUInt32(this.zoneSet);
        }).ConfigureAwait(false);
        if (code == 0 && results.TryGetValue("failed_barriers", out var failed) && failed.Unwrap().Count > 0)
            this.logger.LogInformation("The desktop refused {Count} of {All} edges for the keyboard and mouse ({Edges}) on its displays {Zones}",
                failed.Unwrap().Count, numbered.Count,
                String.Join(" ", numbered.Values.Select(e => $"{e.From.X},{e.From.Y}-{e.To.X},{e.To.Y}")),
                String.Join(" ", zones.Select(r => $"{r.X},{r.Y} {r.Width}x{r.Height}")));
        return code == 0;
    }

    /// <summary>The zones, <c>a(uuii)</c>: each a display's width, height and place on the desktop.</summary>
    static List<Rect> ReadZones(VariantValue zones)
        => Enumerable.Range(0, zones.Count)
            .Select(zones.GetItem)
            .Select(z => new Rect(z.GetItem(2).GetInt32(), z.GetItem(3).GetInt32(), z.GetItem(0).GetUInt32(), z.GetItem(1).GetUInt32()))
            .ToList();

    /// <summary>The socket the captured input comes down, read by libei on a thread of its own.</summary>
    async Task ConnectToEisAsync()
    {
        var connection = this.connection!;
        var handle = await connection.CallMethodAsync(
            DBus.Call(connection, InputPortal.Service, InputPortal.Path, InputCapture, "ConnectToEIS", "oa{sv}", (ref w) =>
            {
                w.WriteObjectPath(this.session!);
                var options = w.WriteDictionaryStart();
                w.WriteDictionaryEnd(options);
            }),
            static (Message reply, object? _) => reply.GetBodyReader().ReadHandle<SafeFileHandle>()).ConfigureAwait(false);
        if (handle == null || handle.IsInvalid)
            return;
        var fd = (int)handle.DangerousGetHandle();
        // libei closes it from now on.
        handle.SetHandleAsInvalid();
        var ei = Libei.ei_new_receiver(IntPtr.Zero);
        Libei.ei_configure_name(ei, "Notcho");
        if (Libei.ei_setup_backend_fd(ei, fd) != 0)
        {
            Libei.ei_unref(ei);
            this.logger.LogWarning("libei couldn't read the desktop's captured input");
            return;
        }
        this.ei = ei;
        this.stopping = false;
        this.reader = new Thread(this.Read) { IsBackground = true, Name = "Notcho input capture" };
        this.reader.Start();
    }

    Task CallAsync(string member, DBus.BodyWriter? options)
    {
        if (this.connection is not { } connection || this.session is not { } session)
            return Task.CompletedTask;
        return connection.CallMethodAsync(DBus.Call(connection, InputPortal.Service, InputPortal.Path, InputCapture, member, "oa{sv}", (ref w) =>
        {
            w.WriteObjectPath(session);
            var dictionary = w.WriteDictionaryStart();
            options?.Invoke(ref w);
            w.WriteDictionaryEnd(dictionary);
        }));
    }

    // ---------------------------------------------------------------------------------------------
    // What the desktop says
    // ---------------------------------------------------------------------------------------------

    void OnActivated(string _, Dictionary<string, VariantValue> options)
    {
        if (!options.TryGetValue("activation_id", out var id))
            return;
        var position = options.TryGetValue("cursor_position", out var p) ? p.Unwrap() : default;
        var at = position.Type == VariantValueType.Struct ? new Point(position.GetItem(0).GetDouble(), position.GetItem(1).GetDouble()) : default;
        KvmEdge edge;
        lock (this.gate)
        {
            var barrier = options.TryGetValue("barrier_id", out var b) ? this.barriers.GetValueOrDefault(b.Unwrap().GetUInt32()) : null;
            edge = barrier?.Edge ?? KvmEdge.Right;
            this.activation = id.Unwrap().GetUInt32();
            this.activeEdge = edge;
            // On the display, as the feature reads a place: a barrier on a right or bottom edge is one past it.
            this.cursor = edge switch
            {
                KvmEdge.Right => new Point(at.X - 1, at.Y),
                KvmEdge.Bottom => new Point(at.X, at.Y - 1),
                _ => at
            };
            this.capturing = false;
            this.lastPush = Environment.TickCount64;
            this.inward = 0;
        }
        this.Push(1);
    }

    /// <summary>A push outward against the barrier the pointer is held at, told to the feature.</summary>
    void Push(double outward)
    {
        Point at;
        KvmEdge edge;
        lock (this.gate)
        {
            at = this.cursor;
            edge = this.activeEdge;
        }
        var (dx, dy) = edge switch
        {
            KvmEdge.Right => (outward, 0d),
            KvmEdge.Left => (-outward, 0d),
            KvmEdge.Bottom => (0d, outward),
            _ => (0d, -outward)
        };
        this.PointerMoved?.Invoke(new PointerMove(at, dx, dy));
    }

    void OnDeactivated()
    {
        bool wasCapturing;
        lock (this.gate)
        {
            wasCapturing = this.capturing;
            this.activation = null;
            this.capturing = false;
        }
        if (wasCapturing)
            this.Ended?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The desktop turned the session off (its displays changed): set up again while still wanted.</summary>
    void OnDisabled()
    {
        this.enabled = false;
        this.barriersSet = false;
        this.OnDeactivated();
        _ = Task.Run(this.ConfigureAsync);
    }

    void OnClosed()
    {
        this.OnDeactivated();
        this.session = null;
        this.enabled = false;
        this.barriersSet = false;
        foreach (var watch in this.watches)
            watch.Dispose();
        this.watches = [];
        this.StopReading();
    }

    // ---------------------------------------------------------------------------------------------
    // Reading what's captured
    // ---------------------------------------------------------------------------------------------

    unsafe void Read()
    {
        var fd = Libei.ei_get_fd(this.ei);
        var poll = new Xlib.PollFd { Fd = fd, Events = Xlib.PollIn };
        while (!this.stopping)
        {
            var ready = Xlib.poll(&poll, 1, 50);
            if (ready > 0)
            {
                Libei.ei_dispatch(this.ei);
                for (var ev = Libei.ei_get_event(this.ei); ev != IntPtr.Zero; ev = Libei.ei_get_event(this.ei))
                {
                    this.Handle(ev);
                    Libei.ei_event_unref(ev);
                }
            }
            this.CheckTime();
        }
    }

    /// <summary>The hard limit while capturing, and a held push let go of once it rests.</summary>
    void CheckTime()
    {
        var now = Environment.TickCount64;
        bool over;
        bool idle;
        lock (this.gate)
        {
            over = this.capturing && now > this.deadline;
            idle = this.activation != null && !this.capturing && now - this.lastPush > LetGoAfter;
        }
        if (over)
        {
            this.logger.LogInformation("The keyboard and mouse came back: the other computer stopped answering");
            this.Release(null, ended: true);
        }
        else if (idle)
            this.Release(null, ended: false);
    }

    void Handle(IntPtr ev)
    {
        var type = Libei.ei_event_get_type(ev);
        if (type == Libei.SeatAdded)
        {
            Libei.ei_seat_bind_capabilities(Libei.ei_event_get_seat(ev), Libei.CapPointer, Libei.CapKeyboard, Libei.CapButton, Libei.CapScroll, 0);
            return;
        }
        if (type == Libei.Disconnect)
        {
            this.logger.LogInformation("The desktop's captured input stream closed");
            return;
        }
        bool capturing;
        lock (this.gate)
            capturing = this.capturing;
        if (!capturing)
        {
            if (type == Libei.PointerMotion)
                this.Held(Libei.ei_event_pointer_get_dx(ev), Libei.ei_event_pointer_get_dy(ev));
            return;
        }
        switch (type)
        {
            case Libei.PointerMotion:
                this.Captured?.Invoke(CapturedInput.Move(Libei.ei_event_pointer_get_dx(ev), Libei.ei_event_pointer_get_dy(ev)));
                break;
            case Libei.Button:
                this.Captured?.Invoke(CapturedInput.Click(ButtonOf(Libei.ei_event_button_get_button(ev)), Libei.ei_event_button_get_is_press(ev)));
                break;
            case Libei.ScrollDelta:
                this.Captured?.Invoke(CapturedInput.Scroll(Libei.ei_event_scroll_get_dx(ev), Libei.ei_event_scroll_get_dy(ev), lines: false));
                break;
            case Libei.ScrollDiscrete:
                this.Captured?.Invoke(CapturedInput.Scroll(Libei.ei_event_scroll_get_discrete_dx(ev) / Libei.Notch, Libei.ei_event_scroll_get_discrete_dy(ev) / Libei.Notch, lines: true));
                break;
            case Libei.KeyboardKey when InputKeys.FromLinux((ushort)Libei.ei_event_keyboard_get_key(ev)) is { } key:
                this.Captured?.Invoke(CapturedInput.Press(key, Libei.ei_event_keyboard_get_key_is_press(ev)));
                break;
        }
    }

    /// <summary>
    /// A move while held at a barrier and not yet crossing: outward, a push for the feature to weigh; inward far enough,
    /// the pointer is let go.
    /// </summary>
    void Held(double dx, double dy)
    {
        KvmEdge edge;
        lock (this.gate)
        {
            if (this.activation == null)
                return;
            edge = this.activeEdge;
        }
        var outward = edge switch
        {
            KvmEdge.Right => dx,
            KvmEdge.Left => -dx,
            KvmEdge.Bottom => dy,
            _ => -dy
        };
        bool back;
        lock (this.gate)
        {
            if (outward > 0)
            {
                this.lastPush = Environment.TickCount64;
                this.inward = 0;
            }
            else
                this.inward -= outward;
            back = this.inward >= PullBack;
        }
        if (back)
            this.Release(null, ended: false);
        else if (outward > 0)
            this.Push(outward);
    }

    /// <summary>The kernel's button (<c>BTN_LEFT</c> on) as Notcho's: 0 left, 1 right, 2 middle, 3 back, 4 forward.</summary>
    static int ButtonOf(uint code) => code switch
    {
        BtnLeft + 1 => 1,
        BtnLeft + 2 => 2,
        BtnLeft + 3 => 3,
        BtnLeft + 4 => 4,
        _ => 0
    };

    void StopReading()
    {
        this.stopping = true;
        this.reader?.Join(TimeSpan.FromSeconds(1));
        this.reader = null;
        if (this.ei != IntPtr.Zero)
            Libei.ei_unref(this.ei);
        this.ei = IntPtr.Zero;
    }

    public void Dispose()
    {
        this.Release(null, ended: false);
        if (this.connection != null && this.session != null)
            _ = InputPortal.CloseAsync(this.connection, this.session);
        this.StopReading();
    }
}
