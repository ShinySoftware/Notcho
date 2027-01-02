using System.Globalization;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Joined windows: a window dragged by its title onto another's, held there a moment and let go, joins it, and the set is
/// arranged in the layout picked (<see cref="JoinLayout"/>); moving or resizing one moves the others with it, shared edges
/// staying shared (<see cref="JoinRules.Follow"/>); minimising one minimises the set, and bringing one back brings them
/// all. A saved window set keeps which were joined. Joins last while Notcho runs, never stored apart from a set.
/// </summary>
/// <remarks>
/// The head's <see cref="IAppWindows"/> is looked at on a timer only while joining is on or something is joined: every
/// <see cref="Idle"/>, and every <see cref="Busy"/> while the button is held, so the others keep up with a drag. What Notcho
/// moved itself is told from what the person moved by the frame it was put at.
/// </remarks>
public sealed class JoinedWindows : IChipLifecycle
{
    static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan Busy = TimeSpan.FromMilliseconds(50);
    /// <summary>How long a joined window can be missing (closed, or on another desktop) before it leaves the set.</summary>
    static readonly TimeSpan MissingFor = TimeSpan.FromSeconds(2);

    /// <summary>A set of joined windows: the windows by id, in their order, as last listed, and their frames as last seen or put.</summary>
    sealed class Group
    {
        public readonly List<string> Ids = [];
        public readonly Dictionary<string, SnapWindow> Windows = [];
        public readonly Dictionary<string, Rect> Frames = [];
        public readonly Dictionary<string, DateTimeOffset> MissingSince = [];
        public JoinLayout Layout;
        public bool Minimized;
    }

    readonly WindowSetsSettings settings;
    readonly IAppWindows? windows;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly List<Group> groups = [];
    IDispatcherTimer? timer;
    bool started;
    /// <summary>The window in front as last seen, and whether the button was held then: to tell a drag of it.</summary>
    (string Id, Rect Frame)? front;
    bool wasDown;
    string? dragged;
    string? over;
    DateTimeOffset overSince;

    public JoinedWindows(WindowSetsSettings settings, IEnumerable<IAppWindows> windows, IDispatcher dispatcher, TimeProvider? time = null)
    {
        this.settings = settings;
        this.windows = windows.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The head can move other apps' windows.</summary>
    public bool IsSupported => this.windows != null;

    /// <summary>What's joined changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Each joined set now: its windows' apps, in their order, and its layout.</summary>
    public IReadOnlyList<(int Index, IReadOnlyList<string> Apps, JoinLayout Layout)> Sets
        => this.groups.Select((g, i) => (i, (IReadOnlyList<string>)g.Ids.Select(id => g.Windows[id].App).ToList(), g.Layout)).ToList();

    /// <summary>Which joined set a window is in, by its id, or -1: for a saved set.</summary>
    public int GroupOf(string windowId) => this.groups.FindIndex(g => g.Ids.Contains(windowId));

    public Task StartAsync(CancellationToken ct)
    {
        if (this.windows == null)
            return Task.CompletedTask;
        this.started = true;
        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(WindowSetsSettings.WindowSetsJoin))
                this.dispatcher.Dispatch(this.Follow);
        };
        this.dispatcher.Dispatch(this.Follow);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.started = false;
        this.dispatcher.Dispatch(() => this.timer?.Stop());
        return Task.CompletedTask;
    }

    /// <summary>Looks at the windows while joining is on or something's joined, and not otherwise.</summary>
    void Follow()
    {
        var want = this.started && (this.settings.WindowSetsJoin || this.groups.Count > 0);
        if (!want)
        {
            this.timer?.Stop();
            return;
        }
        if (this.timer == null)
        {
            this.timer = this.dispatcher.CreateTimer();
            this.timer.Interval = Idle;
            this.timer.Tick += (_, _) => this.Look();
        }
        if (!this.timer.IsRunning)
            this.timer.Start();
    }

    /// <summary>One look at the windows: a timer's tick, and a test's.</summary>
    internal void Look()
    {
        if (this.windows is not { IsTrusted: true } head)
            return;
        var listed = head.Windows();
        var down = head.IsButtonDown;
        var now = this.time.GetUtcNow();
        if (this.timer != null)
            this.timer.Interval = down ? Busy : Idle;
        // A join moves windows itself, so what was listed is stale until the next look.
        var joinedNow = this.settings.WindowSetsJoin && this.WatchDrag(head, listed, down, now);
        this.wasDown = down;
        if (joinedNow)
            return;
        var byId = listed.ToDictionary(w => w.Id);
        foreach (var group in this.groups.ToList())
            this.Keep(head, group, byId, now);
    }

    /// <summary>
    /// A drag of the window in front, held over another's title band for <see cref="JoinRules.JoinHold"/> and let go there,
    /// joins the two. Whether it did.
    /// </summary>
    bool WatchDrag(IAppWindows head, IReadOnlyList<SnapWindow> listed, bool down, DateTimeOffset now)
    {
        var first = listed.FirstOrDefault();
        var previous = this.front;
        this.front = first == null ? null : (first.Id, first.Frame);
        if (down && first != null && previous is { } was && was.Id == first.Id && (Math.Abs(was.Frame.X - first.Frame.X) > 0.5 || Math.Abs(was.Frame.Y - first.Frame.Y) > 0.5))
            this.dragged = first.Id;
        if (down && this.dragged != null)
        {
            var target = JoinRules.JoinTarget(listed.Select(w => (w.Id, w.Frame)).ToList(), this.dragged, head.Pointer);
            if (target != this.over)
            {
                this.over = target;
                this.overSince = now;
            }
            return false;
        }
        var joins = !down && this.wasDown && this.dragged != null && this.over != null && now - this.overSince >= JoinRules.JoinHold;
        if (joins)
            this.Join(head, listed, this.dragged!, this.over!);
        if (!down)
        {
            this.dragged = null;
            this.over = null;
        }
        return joins;
    }

    /// <summary>Joins a window to another (and the set that one's in), arranged in the layout picked, in the room the set had.</summary>
    void Join(IAppWindows head, IReadOnlyList<SnapWindow> listed, string id, string onto)
    {
        var byId = listed.ToDictionary(w => w.Id);
        if (!byId.TryGetValue(id, out var window) || !byId.TryGetValue(onto, out var target))
            return;
        foreach (var other in this.groups.Where(g => g.Ids.Contains(id)).ToList())
            this.Leave(other, id);
        var group = this.groups.FirstOrDefault(g => g.Ids.Contains(onto));
        if (group == null)
        {
            group = new Group { Layout = ReadLayout(this.settings.WindowSetsJoinLayout) };
            group.Ids.Add(onto);
            group.Windows[onto] = target;
            group.Frames[onto] = target.Frame;
            this.groups.Add(group);
        }
        var room = JoinRules.Room(group.Frames.Values);
        group.Ids.Add(id);
        group.Windows[id] = window;
        group.Frames[id] = window.Frame;
        this.Arrange(head, group, room);
        Usage.Action("windowsets.join", ("windows", Count(group.Ids.Count)), ("layout", group.Layout.ToString()));
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.Follow();
    }

    /// <summary>Joins windows already where they go (a saved set opened), as one set.</summary>
    public void JoinAsTheyAre(IReadOnlyList<SnapWindow> windows)
    {
        if (windows.Count < 2)
            return;
        var ids = windows.Select(w => w.Id).ToHashSet();
        foreach (var other in this.groups.ToList())
            other.Ids.Where(ids.Contains).ToList().ForEach(id => this.Leave(other, id));
        var group = new Group { Layout = ReadLayout(this.settings.WindowSetsJoinLayout) };
        foreach (var window in windows)
        {
            group.Ids.Add(window.Id);
            group.Windows[window.Id] = window;
            group.Frames[window.Id] = window.Frame;
        }
        this.groups.Add(group);
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.Follow();
    }

    void Arrange(IAppWindows head, Group group, Rect room)
    {
        var frames = JoinRules.Arrange(group.Layout, room, group.Ids.Count);
        foreach (var (id, frame) in group.Ids.Zip(frames))
            group.Frames[id] = head.Move(group.Windows[id], frame) ?? frame;
    }

    /// <summary>
    /// One set kept together: a member the person moved or resized has the others follow it, one minimised takes the set
    /// with it and one brought back brings them, and one gone for good leaves.
    /// </summary>
    void Keep(IAppWindows head, Group group, IReadOnlyDictionary<string, SnapWindow> listed, DateTimeOffset now)
    {
        foreach (var id in group.Ids.ToList())
        {
            if (listed.TryGetValue(id, out var shown))
            {
                group.Windows[id] = shown;
                group.MissingSince.Remove(id);
            }
        }
        var missing = group.Ids.Where(id => !listed.ContainsKey(id)).ToList();
        var minimized = missing.Where(id => head.IsMinimized(group.Windows[id])).ToList();
        if (!group.Minimized && minimized.Count > 0)
        {
            group.Minimized = true;
            foreach (var id in group.Ids.Where(i => listed.ContainsKey(i)))
                head.SetMinimized(group.Windows[id], true);
            Usage.Action("windowsets.minimize");
            return;
        }
        if (group.Minimized)
        {
            if (missing.Count < group.Ids.Count)
            {
                group.Minimized = false;
                foreach (var id in minimized)
                    head.SetMinimized(group.Windows[id], false);
            }
            return;
        }
        foreach (var id in missing.Except(minimized))
        {
            if (!group.MissingSince.TryGetValue(id, out var since))
                group.MissingSince[id] = now;
            else if (now - since >= MissingFor)
                this.Leave(group, id);
        }
        if (!this.groups.Contains(group))
            return;
        var changed = group.Ids
            .Where(listed.ContainsKey)
            .FirstOrDefault(id => !Same(listed[id].Frame, group.Frames[id]));
        if (changed == null)
            return;
        var before = group.Frames[changed];
        var after = listed[changed].Frame;
        var follow = JoinRules.Follow(group.Ids.Where(listed.ContainsKey).ToDictionary(id => id, id => group.Frames[id]), changed, before, after);
        group.Frames[changed] = after;
        foreach (var (id, frame) in follow)
            group.Frames[id] = head.Move(group.Windows[id], frame) ?? frame;
    }

    static bool Same(Rect a, Rect b) => Math.Abs(a.X - b.X) < 1 && Math.Abs(a.Y - b.Y) < 1 && Math.Abs(a.Width - b.Width) < 1 && Math.Abs(a.Height - b.Height) < 1;

    void Leave(Group group, string id)
    {
        group.Ids.Remove(id);
        group.Windows.Remove(id);
        group.Frames.Remove(id);
        group.MissingSince.Remove(id);
        if (group.Ids.Count < 2)
            this.groups.Remove(group);
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.Follow();
    }

    /// <summary>The set the window in front is in, or none.</summary>
    Group? FrontGroup()
    {
        if (this.windows is not { IsTrusted: true } head || head.Windows().FirstOrDefault() is not { } first)
            return null;
        return this.groups.FirstOrDefault(g => g.Ids.Contains(first.Id));
    }

    /// <summary>Lets go of a set, by its place in <see cref="Sets"/>, or the one the window in front is in.</summary>
    public void LetGo(int? index = null)
    {
        var group = index is { } i && i >= 0 && i < this.groups.Count ? this.groups[i] : this.FrontGroup();
        if (group == null)
            return;
        this.groups.Remove(group);
        Usage.Action("windowsets.unjoin");
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.Follow();
    }

    /// <summary>Arranges a set again (by its place in <see cref="Sets"/>, or the window in front's) in a layout, or the next one.</summary>
    public void Rearrange(int? index = null, JoinLayout? layout = null)
    {
        if (this.windows is not { IsTrusted: true } head)
            return;
        var group = index is { } i && i >= 0 && i < this.groups.Count ? this.groups[i] : this.FrontGroup();
        if (group == null)
            return;
        group.Layout = layout ?? (JoinLayout)(((int)group.Layout + 1) % Enum.GetValues<JoinLayout>().Length);
        this.Arrange(head, group, JoinRules.Room(group.Frames.Values));
        Usage.Action("windowsets.arrange", ("layout", group.Layout.ToString()));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A stored layout's name read back; columns for one this version doesn't know.</summary>
    public static JoinLayout ReadLayout(string? name) => Enum.TryParse<JoinLayout>(name, out var layout) ? layout : JoinLayout.Columns;

    static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}
