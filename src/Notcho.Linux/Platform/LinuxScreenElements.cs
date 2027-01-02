using Notcho.Platform;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The controls of the window in front on Linux, read through AT-SPI (the accessibility bus that GTK, Qt, Firefox and
/// LibreOffice all speak), and used through it (<see cref="Act"/>): each control's own actions, text, value, selection
/// and focus, so nothing is clicked or typed. The window in front is the one AT-SPI marks active, which is how the
/// Assistant knows it under Wayland, where nothing else says. A password field is given by its role alone and is never
/// typed into. No permission is asked: the desktop's accessibility bus is open to the person's own apps.
/// </summary>
/// <remarks>
/// AT-SPI says where a control is on the screen only under X11; under Wayland each app knows only its own window, so a
/// control there has no place (<see cref="ScreenElement.Frame"/> empty), and the Assistant uses it by its id without
/// pointing at it. Every call is a D-Bus round trip to the app, so a walk goes a level at a time with the calls of a
/// level side by side, skipping what isn't showing, and stops at <see cref="Budget"/> with what it has. The last read's
/// controls are held by their bus name and path until the next read, so a step names one by its id.
/// </remarks>
[Singleton]
sealed class LinuxScreenElements : IScreenElements
{
    static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);
    static readonly TimeSpan ActBudget = TimeSpan.FromSeconds(3);
    const int MostNodes = 1500;
    const int Deepest = 40;

    const string Accessible = "org.a11y.atspi.Accessible";
    const string Action = "org.a11y.atspi.Action";
    const string Component = "org.a11y.atspi.Component";
    const string EditableText = "org.a11y.atspi.EditableText";
    const string Selection = "org.a11y.atspi.Selection";
    const string Value = "org.a11y.atspi.Value";
    const string TextInterface = "org.a11y.atspi.Text";
    const string Registry = "org.a11y.atspi.Registry";
    const string RootPath = "/org/a11y/atspi/accessible/root";
    const string NullPath = "/org/a11y/atspi/null";

    // AtspiStateType bits in the first word of GetState.
    const int Active = 1;
    const int Checked = 4;
    const int Enabled = 8;
    const int Focusable = 11;
    const int Sensitive = 24;
    const int Showing = 25;
    const int Visible = 30;

    // AtspiRole values for what's kept, and what each is called.
    static readonly Dictionary<uint, string> Usable = new()
    {
        [7] = "checkbox", [8] = "menu item", [11] = "combo box", [32] = "list item", [33] = "menu", [35] = "menu item",
        [37] = "tab", [40] = "secure text field", [43] = "button", [44] = "radio button", [45] = "menu item", [51] = "slider",
        [52] = "stepper", [56] = "cell", [61] = "text field", [62] = "toggle button", [79] = "text field", [88] = "link",
        [91] = "tree item", [129] = "button", [130] = "switch", [90] = "row"
    };

    static readonly Dictionary<uint, string> Telling = new()
    {
        [29] = "text", [27] = "image", [83] = "heading", [73] = "text", [116] = "text", [101] = "notification", [2] = "alert"
    };

    const uint PasswordText = 40;
    const uint ScrollPane = 49;
    const uint ScrollBar = 48;
    const uint ComboBox = 11;

    readonly Lock gate = new();
    DBusConnection? bus;
    Dictionary<string, Node> held = new(StringComparer.OrdinalIgnoreCase);
    Node? heldWindow;

    /// <summary>An accessible object: the app's name on the accessibility bus and its path there.</summary>
    readonly record struct Node(string Bus, string Path)
    {
        public bool IsNull => this.Path == NullPath || String.IsNullOrEmpty(this.Bus);
    }

    /// <summary>What a node said when it was read.</summary>
    sealed record Facts(Node Node, uint Role, string? Name, uint States, List<Node> Children);

    public bool IsTrusted => true;

    public void RequestTrust() { }

    public bool CanAct => true;

    // ---------------------------------------------------------------------------------------------
    // The window in front
    // ---------------------------------------------------------------------------------------------

    public (string App, int ProcessId)? FrontApp() => Wait(this.FrontAppAsync, null, Budget);

    async Task<(string App, int ProcessId)?> FrontAppAsync()
    {
        var front = await this.ActiveWindowAsync(null).ConfigureAwait(false);
        return front is { } found ? (found.App, found.ProcessId) : null;
    }

    /// <summary>The active window (of the app with that process id, when one's given), its app's name and process.</summary>
    async Task<(Node Window, string App, int ProcessId)?> ActiveWindowAsync(int? processId)
    {
        var bus = await this.BusAsync().ConfigureAwait(false);
        var apps = await Children(bus, new Node(Registry, RootPath)).ConfigureAwait(false);
        var named = await Task.WhenAll(apps.Select(async app => (App: app, Pid: await ProcessOf(bus, app.Bus).ConfigureAwait(false)))).ConfigureAwait(false);
        var me = Environment.ProcessId;
        var candidates = named.Where(a => a.Pid != me && a.Pid > 0 && (processId == null || a.Pid == processId)).ToList();
        (Node Window, string App, int ProcessId)? showing = null;
        foreach (var (app, pid) in candidates)
        {
            var windows = await Children(bus, app).ConfigureAwait(false);
            var states = await Task.WhenAll(windows.Select(w => States(bus, w))).ConfigureAwait(false);
            var active = windows.Zip(states).Where(w => Has(w.Second, Active)).Select(w => (Node?)w.First).FirstOrDefault();
            var name = await Text(bus, app, "Name").ConfigureAwait(false) ?? "";
            if (active is { } window)
                return (window, name, pid);
            // For a given app that isn't in front, its first window that shows.
            var first = windows.Zip(states).Where(w => Has(w.Second, Showing)).Select(w => (Node?)w.First).FirstOrDefault();
            if (processId != null && first is { } shown && showing == null)
                showing = (shown, name, pid);
        }
        return showing;
    }

    // ---------------------------------------------------------------------------------------------
    // The keyboard's control, for Drive
    // ---------------------------------------------------------------------------------------------

    /// <summary>AtspiStateType's bit for the control that has the keyboard.</summary>
    const int FocusedState = 12;

    /// <summary>How long the walk for the focused control may take before it gives the app alone.</summary>
    static readonly TimeSpan FocusBudget = TimeSpan.FromSeconds(1.5);

    /// <summary>AT-SPI says which control has the keyboard by its state, so the active window is walked for it.</summary>
    public bool CanTellFocus => true;

    public ScreenFocus? Focused() => Wait(this.FocusedAsync, null, FocusBudget + TimeSpan.FromSeconds(1));

    /// <summary>
    /// The control in the active window whose state says it has the keyboard, with whether it's a password field (by its
    /// role, as a read gives it). AT-SPI has no call that names it, so the window is walked a level at a time through what
    /// shows, as a read is, and stops at the first found; a window too big to walk within <see cref="FocusBudget"/>, or
    /// with nothing focused, gives its app alone, as the other heads do for an app that doesn't answer.
    /// </summary>
    async Task<ScreenFocus?> FocusedAsync()
    {
        var bus = await this.BusAsync().ConfigureAwait(false);
        if (await this.ActiveWindowAsync(null).ConfigureAwait(false) is not { } front)
            return null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var level = new List<Node> { front.Window };
        var seen = 0;
        var depth = 0;
        while (level.Count > 0 && depth < Deepest && seen < MostNodes && clock.Elapsed < FocusBudget)
        {
            var read = (await Task.WhenAll(level.Select(n => Describe(bus, n))).ConfigureAwait(false)).OfType<Facts>().ToList();
            seen += read.Count;
            var focused = read.FirstOrDefault(f => depth > 0 && Has(f.States, FocusedState));
            if (focused != null)
            {
                var secure = focused.Role == PasswordText;
                var role = Usable.TryGetValue(focused.Role, out var usable) ? usable : Telling.GetValueOrDefault(focused.Role);
                return new ScreenFocus(front.App, front.ProcessId, role ?? "control", Clean(focused.Name), secure);
            }
            level = read.Where(f => Has(f.States, Showing) || depth == 0).SelectMany(f => f.Children).Take(MostNodes - seen).ToList();
            depth++;
        }
        return new ScreenFocus(front.App, front.ProcessId, null, null, false);
    }

    // ---------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------

    public IReadOnlyList<ScreenElement> Read(int processId, int most)
    {
        if (most <= 0)
            return [];
        return Wait(() => this.ReadAsync(processId, most), [], Budget + TimeSpan.FromSeconds(1));
    }

    async Task<IReadOnlyList<ScreenElement>> ReadAsync(int processId, int most)
    {
        var bus = await this.BusAsync().ConfigureAwait(false);
        if (await this.ActiveWindowAsync(processId).ConfigureAwait(false) is not { } front)
            return [];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var facts = new Dictionary<Node, Facts>();
        var level = new List<Node> { front.Window };
        var depth = 0;
        while (level.Count > 0 && depth < Deepest && facts.Count < MostNodes && clock.Elapsed < Budget)
        {
            var read = await Task.WhenAll(level.Select(n => Describe(bus, n))).ConfigureAwait(false);
            foreach (var fact in read.OfType<Facts>())
                facts[fact.Node] = fact;
            // Only what shows has anything worth reading under it.
            level = read.OfType<Facts>().Where(f => Has(f.States, Showing) || depth == 0).SelectMany(f => f.Children).Take(MostNodes - facts.Count).ToList();
            depth++;
        }

        var places = !X11.IsWaylandSession;
        var kept = new List<(Node Node, Facts Facts, string Role)>();
        Order(front.Window, facts, kept, most, null);
        var frames = places
            ? await Task.WhenAll(kept.Select(k => Extents(bus, k.Node))).ConfigureAwait(false)
            : kept.Select(_ => default(CaptureRect)).ToArray();
        var values = await Task.WhenAll(kept.Select(k => k.Facts.Role == PasswordText ? Task.FromResult<string?>(null) : ValueText(bus, k.Node, k.Facts.Role))).ConfigureAwait(false);

        var found = new List<ScreenElement>();
        var handles = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, (node, fact, role)) in kept.Index())
        {
            var id = $"e{index + 1}";
            handles[id] = node;
            var secure = fact.Role == PasswordText;
            var enabled = Has(fact.States, Enabled) || Has(fact.States, Sensitive);
            found.Add(new ScreenElement(id, role, Clean(fact.Name), secure ? null : values[index], frames[index], secure, enabled));
        }
        lock (this.gate)
        {
            this.held = handles;
            this.heldWindow = front.Window;
        }
        return found;
    }

    /// <summary>
    /// The controls worth listing, in the app's own order (depth first), until there are enough. A label inside a control
    /// that says what the control's name says already (a GTK button's own text) isn't listed again.
    /// </summary>
    static void Order(Node node, Dictionary<Node, Facts> facts, List<(Node, Facts, string)> kept, int most, string? within)
    {
        if (kept.Count >= most || !facts.TryGetValue(node, out var fact))
            return;
        var shows = Has(fact.States, Showing) || Has(fact.States, Visible);
        var name = Clean(fact.Name);
        var isUsable = Usable.TryGetValue(fact.Role, out var usable);
        if (shows && isUsable)
            kept.Add((node, fact, usable!));
        else if (shows && Telling.TryGetValue(fact.Role, out var telling) && name != null && name != within)
            kept.Add((node, fact, telling));
        var said = isUsable ? name ?? within : within;
        foreach (var child in fact.Children)
            Order(child, facts, kept, most, said);
    }

    static async Task<Facts?> Describe(DBusConnection bus, Node node)
    {
        try
        {
            var role = RoleOf(bus, node);
            var name = Text(bus, node, "Name");
            var states = States(bus, node);
            var children = Children(bus, node);
            await Task.WhenAll(role, name, states, children).ConfigureAwait(false);
            return new Facts(node, role.Result, name.Result, states.Result, children.Result);
        }
        catch (Exception)
        {
            // A control that went away as it was read, or an app that won't answer: left out.
            return null;
        }
    }

    /// <summary>A field's text or a checkbox's state, as a person reading the screen would say it.</summary>
    static async Task<string?> ValueText(DBusConnection bus, Node node, uint role)
    {
        try
        {
            if (role is 61 or 79 or ComboBox)
            {
                var text = await bus.CallMethodAsync(
                    DBus.Call(bus, node.Bus, node.Path, TextInterface, "GetText", "ii", (ref w) =>
                    {
                        w.WriteInt32(0);
                        w.WriteInt32(-1);
                    }),
                    static (Message reply, object? _) => reply.GetBodyReader().ReadString()).ConfigureAwait(false);
                return Clean(text?.Length > 200 ? text[..200] : text);
            }
            if (role is 51 or 52)
                return (await Number(bus, node, "CurrentValue").ConfigureAwait(false))?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            if (role is 7 or 62 or 130 or 44)
                return Has(await States(bus, node).ConfigureAwait(false), Checked) ? "on" : "off";
        }
        catch (Exception)
        {
            // It has no text or value to give.
        }
        return null;
    }

    // ---------------------------------------------------------------------------------------------
    // Acting
    // ---------------------------------------------------------------------------------------------

    public string? Act(string? id, ScreenAction action) => Wait(() => this.ActAsync(id, action), "The app didn't answer in time.", ActBudget);

    async Task<string?> ActAsync(string? id, ScreenAction action)
    {
        var bus = await this.BusAsync().ConfigureAwait(false);
        Node node;
        lock (this.gate)
        {
            if (id == null)
            {
                if (this.heldWindow is not { } window)
                    return "Look at the screen first.";
                node = window;
            }
            else if (!this.held.TryGetValue(id, out node))
            {
                return $"there's no {id} in the latest look.";
            }
        }
        var name = id ?? "the window";
        try
        {
            return action.Kind switch
            {
                ScreenActionKind.Press => await Press(bus, node, name).ConfigureAwait(false),
                ScreenActionKind.Focus => await Bool(bus, node, Component, "GrabFocus").ConfigureAwait(false) ? null : $"{name} can't take the focus.",
                ScreenActionKind.SetText => await SetText(bus, node, name, action.Text ?? "").ConfigureAwait(false),
                ScreenActionKind.Pick => await Pick(bus, node, name, action.Text ?? "").ConfigureAwait(false),
                ScreenActionKind.Scroll => await Scroll(bus, node, action, inside: id == null).ConfigureAwait(false),
                ScreenActionKind.Reveal => await ScrollTo(bus, node).ConfigureAwait(false) ? null : $"{name} can't be scrolled into view.",
                ScreenActionKind.Increase => await Step(bus, node, name, action.Amount).ConfigureAwait(false),
                ScreenActionKind.Decrease => await Step(bus, node, name, -action.Amount).ConfigureAwait(false),
                ScreenActionKind.ShowMenu => await DoNamed(bus, node, ["menu", "showmenu", "popup", "show menu"]).ConfigureAwait(false) ? null : $"{name} has no menu.",
                _ => "That can't be done."
            };
        }
        catch (DBusErrorReplyException ex)
        {
            return $"it couldn't be done ({ex.ErrorName}).";
        }
    }

    /// <summary>What a click does: its press, click, activate or toggle action, else its first action.</summary>
    static async Task<string?> Press(DBusConnection bus, Node node, string name)
    {
        if (await DoNamed(bus, node, ["click", "press", "activate", "toggle", "jump", "open", "select"]).ConfigureAwait(false))
            return null;
        var count = await ActionCount(bus, node).ConfigureAwait(false);
        return count > 0 && await DoAction(bus, node, 0).ConfigureAwait(false) ? null : $"{name} can't be pressed.";
    }

    static async Task<string?> SetText(DBusConnection bus, Node node, string name, string text)
    {
        if (await RoleOf(bus, node).ConfigureAwait(false) == PasswordText)
            return "it's a password field, which the Assistant never types into.";
        await Bool(bus, node, Component, "GrabFocus").ConfigureAwait(false);
        var done = await bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, EditableText, "SetTextContents", "s", (ref w) => w.WriteString(text)),
            static (Message reply, object? _) => reply.GetBodyReader().ReadBool()).ConfigureAwait(false);
        return done ? null : $"{name}'s text can't be set.";
    }

    /// <summary>
    /// An option picked: the descendant (three levels down, a combo box's menu among them) named as asked pressed, or
    /// chosen through the control's selection; where there's none, its options named.
    /// </summary>
    static async Task<string?> Pick(DBusConnection bus, Node node, string name, string option)
    {
        var options = await Named(bus, node, 0).ConfigureAwait(false);
        var wanted = option.Trim();
        var match = options.FirstOrDefault(o => String.Equals(o.Name, wanted, StringComparison.CurrentCultureIgnoreCase));
        if (match.Name == null)
            match = options.Where(o => o.Name.StartsWith(wanted, StringComparison.CurrentCultureIgnoreCase)).OrderBy(o => o.Name.Length).FirstOrDefault();
        if (match.Name == null)
            return options.Count == 0
                ? $"{name} has no option \"{option}\"."
                : $"{name} has no option \"{option}\". Its options: {String.Join(", ", options.Select(o => o.Name).Distinct().Take(30))}.";
        if (match.IndexInParent >= 0 && match.Parent == node)
        {
            var selected = await TrySelect(bus, node, match.IndexInParent).ConfigureAwait(false);
            if (selected)
                return null;
        }
        return await Press(bus, match.Node, $"\"{option}\"").ConfigureAwait(false);
    }

    static async Task<bool> TrySelect(DBusConnection bus, Node parent, int index)
    {
        try
        {
            return await bus.CallMethodAsync(
                DBus.Call(bus, parent.Bus, parent.Path, Selection, "SelectChild", "i", (ref w) => w.WriteInt32(index)),
                static (Message reply, object? _) => reply.GetBodyReader().ReadBool()).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            return false;
        }
    }

    /// <summary>Descendants that say something, with their parent and place in it, three levels down at most.</summary>
    static async Task<List<(Node Node, string Name, Node Parent, int IndexInParent)>> Named(DBusConnection bus, Node node, int depth)
    {
        var found = new List<(Node, string, Node, int)>();
        if (depth > 3)
            return found;
        var children = await Children(bus, node).ConfigureAwait(false);
        var names = await Task.WhenAll(children.Take(500).Select(c => Text(bus, c, "Name"))).ConfigureAwait(false);
        foreach (var (index, child) in children.Take(500).Index())
        {
            var said = Clean(names[index]);
            if (said != null)
                found.Add((child, said, node, index));
            else
                found.AddRange(await Named(bus, child, depth + 1).ConfigureAwait(false));
        }
        return found;
    }

    /// <summary>
    /// A scroll pane moved by pages: the one the control is in (or, for the window, the biggest inside it), its scroll
    /// bar's value moved by most of what the pane shows.
    /// </summary>
    static async Task<string?> Scroll(DBusConnection bus, Node node, ScreenAction action, bool inside)
    {
        var pane = inside ? await FirstPane(bus, node, 0).ConfigureAwait(false) : await EnclosingPane(bus, node).ConfigureAwait(false);
        if (pane is not { } found)
            return "there's nothing to scroll there.";
        var vertical = action.Direction is ScrollDirection.Up or ScrollDirection.Down;
        var bars = (await Children(bus, found).ConfigureAwait(false)).ToList();
        var roles = await Task.WhenAll(bars.Select(b => RoleOf(bus, b))).ConfigureAwait(false);
        var states = await Task.WhenAll(bars.Select(b => States(bus, b))).ConfigureAwait(false);
        var bar = bars.Select((b, i) => (Bar: b, Role: roles[i], States: states[i]))
            .Where(b => b.Role == ScrollBar && Has(b.States, 29) == vertical)
            .Select(b => (Node?)b.Bar)
            .FirstOrDefault();
        if (bar is not { } scrollBar)
            return vertical ? "it doesn't scroll up and down." : "it doesn't scroll sideways.";
        var now = await Number(bus, scrollBar, "CurrentValue").ConfigureAwait(false) ?? 0;
        var least = await Number(bus, scrollBar, "MinimumValue").ConfigureAwait(false) ?? 0;
        var most = await Number(bus, scrollBar, "MaximumValue").ConfigureAwait(false) ?? 0;
        var extents = await Extents(bus, found, coordinates: 1).ConfigureAwait(false);
        var shown = vertical ? extents.Height : extents.Width;
        var page = shown > 0 && most - least > shown ? shown * 0.9 : (most - least) / 10;
        var sign = action.Direction is ScrollDirection.Down or ScrollDirection.Right ? 1 : -1;
        var next = Math.Clamp(now + sign * page * Math.Max(1, action.Amount), least, most);
        await DBus.Set(bus, scrollBar.Bus, scrollBar.Path, Value, "CurrentValue", (ref w) => w.WriteVariantDouble(next)).ConfigureAwait(false);
        return null;
    }

    static async Task<Node?> EnclosingPane(DBusConnection bus, Node node)
    {
        var current = node;
        foreach (var _ in Enumerable.Range(0, 30))
        {
            if (await RoleOf(bus, current).ConfigureAwait(false) == ScrollPane)
                return current;
            var parent = await Parent(bus, current).ConfigureAwait(false);
            if (parent.IsNull)
                return null;
            current = parent;
        }
        return null;
    }

    static async Task<Node?> FirstPane(DBusConnection bus, Node node, int depth)
    {
        if (depth > 10)
            return null;
        var children = await Children(bus, node).ConfigureAwait(false);
        var roles = await Task.WhenAll(children.Select(c => RoleOf(bus, c))).ConfigureAwait(false);
        var panes = children.Where((_, i) => roles[i] == ScrollPane).ToList();
        if (panes.Count > 0)
        {
            var sizes = await Task.WhenAll(panes.Select(p => Extents(bus, p, coordinates: 1))).ConfigureAwait(false);
            return panes.Zip(sizes).OrderByDescending(p => p.Second.Width * p.Second.Height).First().First;
        }
        foreach (var child in children)
        {
            var inside = await FirstPane(bus, child, depth + 1).ConfigureAwait(false);
            if (inside != null)
                return inside;
        }
        return null;
    }

    /// <summary>A slider or a spin button moved by steps of its least increment (a tenth of its range where it gives none).</summary>
    static async Task<string?> Step(DBusConnection bus, Node node, string name, int steps)
    {
        var now = await Number(bus, node, "CurrentValue").ConfigureAwait(false);
        if (now is not { } value)
            return steps > 0 ? $"{name} can't be stepped up." : $"{name} can't be stepped down.";
        var least = await Number(bus, node, "MinimumValue").ConfigureAwait(false) ?? 0;
        var most = await Number(bus, node, "MaximumValue").ConfigureAwait(false) ?? 0;
        var increment = await Number(bus, node, "MinimumIncrement").ConfigureAwait(false) ?? 0;
        if (increment <= 0)
            increment = Math.Max(1, (most - least) / 10);
        var next = Math.Clamp(value + steps * increment, least, most);
        await DBus.Set(bus, node.Bus, node.Path, Value, "CurrentValue", (ref w) => w.WriteVariantDouble(next)).ConfigureAwait(false);
        return null;
    }

    static async Task<bool> ScrollTo(DBusConnection bus, Node node)
    {
        const uint anywhere = 6;
        return await bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, Component, "ScrollTo", "u", (ref w) => w.WriteUInt32(anywhere)),
            static (Message reply, object? _) => reply.GetBodyReader().ReadBool()).ConfigureAwait(false);
    }

    /// <summary>Does the first of the control's actions with one of these names; false when it has none of them.</summary>
    static async Task<bool> DoNamed(DBusConnection bus, Node node, string[] names)
    {
        var count = await ActionCount(bus, node).ConfigureAwait(false);
        foreach (var index in Enumerable.Range(0, Math.Min(count, 20)))
        {
            var actionName = await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, Action, "GetName", "i", (ref w) => w.WriteInt32(index)),
                static (Message reply, object? _) => reply.GetBodyReader().ReadString()).ConfigureAwait(false);
            if (names.Contains(actionName.Trim(), StringComparer.OrdinalIgnoreCase))
                return await DoAction(bus, node, index).ConfigureAwait(false);
        }
        return false;
    }

    static async Task<int> ActionCount(DBusConnection bus, Node node)
    {
        try
        {
            var count = await DBus.Get(bus, node.Bus, node.Path, Action, "NActions").ConfigureAwait(false);
            return count.Unwrap().GetInt32();
        }
        catch (DBusErrorReplyException)
        {
            return 0;
        }
    }

    static Task<bool> DoAction(DBusConnection bus, Node node, int index)
        => bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, Action, "DoAction", "i", (ref w) => w.WriteInt32(index)),
            static (Message reply, object? _) => reply.GetBodyReader().ReadBool());

    static async Task<bool> Bool(DBusConnection bus, Node node, string @interface, string member)
    {
        try
        {
            return await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, @interface, member),
                static (Message reply, object? _) => reply.GetBodyReader().ReadBool()).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The bus and the calls
    // ---------------------------------------------------------------------------------------------

    /// <summary>The accessibility bus, whose address the session bus's <c>org.a11y.Bus</c> gives; connected once.</summary>
    async Task<DBusConnection> BusAsync()
    {
        lock (this.gate)
        {
            if (this.bus != null)
                return this.bus;
        }
        var address = await DBusConnection.Session.CallMethodAsync(
            DBus.Call(DBusConnection.Session, "org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress"),
            static (Message reply, object? _) => reply.GetBodyReader().ReadString()).ConfigureAwait(false);
        var connection = new DBusConnection(address);
        await connection.ConnectAsync().ConfigureAwait(false);
        lock (this.gate)
        {
            if (this.bus != null)
            {
                connection.Dispose();
                return this.bus;
            }
            this.bus = connection;
            return connection;
        }
    }

    static async Task<int> ProcessOf(DBusConnection bus, string name)
    {
        try
        {
            return (int)await bus.CallMethodAsync(
                DBus.Call(bus, "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "GetConnectionUnixProcessID", "s", (ref w) => w.WriteString(name)),
                static (Message reply, object? _) => reply.GetBodyReader().ReadUInt32()).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            return 0;
        }
    }

    static Task<List<Node>> Children(DBusConnection bus, Node node)
        => bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, Accessible, "GetChildren"),
            static (Message reply, object? _) =>
            {
                var reader = reply.GetBodyReader();
                var found = new List<Node>();
                var end = reader.ReadArrayStart(DBusType.Struct);
                while (reader.HasNext(end))
                {
                    reader.AlignStruct();
                    var name = reader.ReadString();
                    var path = reader.ReadObjectPathAsString();
                    var child = new Node(name, path);
                    if (!child.IsNull)
                        found.Add(child);
                }
                return found;
            });

    static async Task<Node> Parent(DBusConnection bus, Node node)
    {
        var parent = await DBus.Get(bus, node.Bus, node.Path, Accessible, "Parent").ConfigureAwait(false);
        var fields = parent.Unwrap();
        return new Node(fields.GetItem(0).GetString(), fields.GetItem(1).GetObjectPathAsString());
    }

    static Task<uint> RoleOf(DBusConnection bus, Node node)
        => bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, Accessible, "GetRole"),
            static (Message reply, object? _) => reply.GetBodyReader().ReadUInt32());

    /// <summary>The first word of the control's states (every state Notcho asks about is in it).</summary>
    static Task<uint> States(DBusConnection bus, Node node)
        => bus.CallMethodAsync(
            DBus.Call(bus, node.Bus, node.Path, Accessible, "GetState"),
            static (Message reply, object? _) =>
            {
                var words = reply.GetBodyReader().ReadArrayOfUInt32();
                return words.Length > 0 ? words[0] : 0u;
            });

    static async Task<string?> Text(DBusConnection bus, Node node, string property)
    {
        try
        {
            return (await DBus.Get(bus, node.Bus, node.Path, Accessible, property).ConfigureAwait(false)).Unwrap().GetString();
        }
        catch (DBusErrorReplyException)
        {
            return null;
        }
    }

    static async Task<double?> Number(DBusConnection bus, Node node, string property)
    {
        try
        {
            return (await DBus.Get(bus, node.Bus, node.Path, Value, property).ConfigureAwait(false)).Unwrap().GetDouble();
        }
        catch (DBusErrorReplyException)
        {
            return null;
        }
    }

    /// <summary>
    /// Where the control is: on the screen (<paramref name="coordinates"/> 0, which only X11 gives right), or in its
    /// window (1), in the desktop's points; empty where it won't say.
    /// </summary>
    static async Task<CaptureRect> Extents(DBusConnection bus, Node node, uint coordinates = 0)
    {
        try
        {
            return await bus.CallMethodAsync(
                DBus.Call(bus, node.Bus, node.Path, Component, "GetExtents", "u", (ref w) => w.WriteUInt32(coordinates)),
                static (Message reply, object? _) =>
                {
                    var reader = reply.GetBodyReader();
                    reader.AlignStruct();
                    var x = reader.ReadInt32();
                    var y = reader.ReadInt32();
                    var width = reader.ReadInt32();
                    var height = reader.ReadInt32();
                    return width > 0 && height > 0 ? new CaptureRect(x, y, width, height) : default;
                }).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            return default;
        }
    }

    static bool Has(uint states, int state) => state < 32 && (states & (1u << state)) != 0;

    static string? Clean(string? text) => String.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Runs a call on the thread pool and waits for it, up to a limit: the screen tools ask synchronously.</summary>
    static T Wait<T>(Func<Task<T>> call, T otherwise, TimeSpan limit)
    {
        try
        {
            var task = Task.Run(call);
            return task.Wait(limit) ? task.Result : otherwise;
        }
        catch (Exception)
        {
            return otherwise;
        }
    }
}
