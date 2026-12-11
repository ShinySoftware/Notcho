using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Drawing on the screen while presenting: the head's <see cref="IScreenDrawing"/> started with one of the tools and
/// stopped again, from a tool's key (drawing while it's held), from the notch's buttons (drawing until a right click or
/// Esc), what it drew taken away when it stops or kept until it's cleared, as that tool says; and Clear, from its one key
/// or the notch. Tools are the person's own list: several of a kind, each with its own colour, line, key and keep.
/// </summary>
[Singleton]
public sealed class DrawService : IChipLifecycle
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Draw";
    /// <summary>Clear's key owner with <see cref="IGlobalKey"/>; each tool's is <see cref="KeyOwner(string)"/>.</summary>
    public const string ClearOwner = "Draw.Clear";
    const string OwnerPrefix = "Draw.";

    /// <summary>The kinds of tool there are, in the order Settings offers to add them.</summary>
    public static readonly IReadOnlyList<DrawTool> Kinds = [DrawTool.Pen, DrawTool.Circle, DrawTool.Arrow, DrawTool.Rectangle];

    /// <summary>Esc heard by the overlay and by the keys within this is one press.</summary>
    static readonly TimeSpan SamePress = TimeSpan.FromMilliseconds(400);

    /// <summary>The colours a new tool is given: the first its kind doesn't have yet, so a second arrow is told apart at once.</summary>
    static readonly string[] NewColours = ["#FF3B30", "#0A84FF", "#FFD60A", "#30D158", "#FF9F0A", "#FF375F", "#FFFFFF", "#000000"];

    readonly IScreenDrawing? drawing;
    readonly IGlobalKey? key;
    readonly DrawSettings settings;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly TimeProvider time;
    /// <summary>The owners watched now, so a tool turned off or removed has its key let go.</summary>
    readonly HashSet<string> watching = [];
    DateTimeOffset stoppedAt = DateTimeOffset.MinValue;
    /// <summary>Something was drawn since the tool drawing now started: it goes or stays when that tool stops.</summary>
    bool drewSinceStart;
    /// <summary>Something drawn by a tool that's stopped is still on the screen.</summary>
    bool kept;
    bool started;

    public DrawService(IEnumerable<IScreenDrawing> drawings, IEnumerable<IGlobalKey> keys, DrawSettings settings, IDispatcher dispatcher, ILogger<DrawService> logger, TimeProvider? time = null)
    {
        this.drawing = drawings.FirstOrDefault();
        this.key = keys.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>A tool's owner with <see cref="IGlobalKey"/>, by its id.</summary>
    public static string KeyOwner(string id) => OwnerPrefix + id;

    /// <summary>The head can draw on the screen (macOS, Windows).</summary>
    public bool IsSupported => this.drawing != null;

    /// <summary>Every drawing tool, on or off, in the tab's order.</summary>
    public IReadOnlyList<DrawToolEntry> Tools => this.settings.Tools;

    /// <summary>The tools turned on: in the tab, their keys watched.</summary>
    public IReadOnlyList<DrawToolEntry> ToolsOn => this.Tools.Where(t => t.On).ToList();

    /// <summary>Clear is turned on: in the tab, its key watched.</summary>
    public bool ClearOn => this.settings.DrawClearOn;

    /// <summary>The id of the tool drawing now: the overlay has the mouse. Null while it doesn't.</summary>
    public string? Active { get; private set; }

    /// <summary>Drawing was started by holding a tool's key, so letting it go stops it.</summary>
    public bool IsHeld { get; private set; }

    /// <summary>Something is drawn on the screen now.</summary>
    public bool HasDrawing => this.kept || this.drewSinceStart;

    /// <summary>The tool drawing, what's drawn, or the tools changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public DrawToolEntry? Find(string id) => this.Tools.FirstOrDefault(t => t.Id == id);

    /// <summary>A tool's name: its kind's, numbered when it's not the first of its kind ("Arrow 2").</summary>
    public string NameOf(DrawToolEntry tool, Func<DrawTool, string> kindName)
    {
        var index = this.Tools.Where(t => t.Type == tool.Type).ToList().FindIndex(t => t.Id == tool.Id);
        return index > 0 ? $"{kindName(tool.Type)} {index + 1}" : kindName(tool.Type);
    }

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || this.drawing == null)
            return Task.CompletedTask;
        this.started = true;
        this.drawing.Drawn += (_, _) => this.dispatcher.Dispatch(this.OnDrawn);
        this.drawing.StopRequested += (_, _) => this.dispatcher.Dispatch(this.Stop);
        this.key?.Changed += (_, e) => this.OnKey(e);
        this.settings.Changed += (_, name) => this.SettingChanged(name);
        this.FollowKeys();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        foreach (var owner in this.watching)
            this.key?.Stop(owner);
        this.watching.Clear();
        this.drawing?.Stop(discard: false);
        this.drawing?.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Starts drawing with a tool, or switches to it; from the notch, until a right click, Esc, or the tool again.</summary>
    public void Start(string id) => this.Begin(id, held: false);

    /// <summary>The notch's tool button: starts drawing with it, or stops when it's the tool drawing now.</summary>
    public void Toggle(string id)
    {
        if (this.Active == id)
            this.Stop();
        else
            this.Start(id);
    }

    /// <summary>The mouse goes through again; what this tool drew goes with it unless the tool keeps it until cleared.</summary>
    public void Stop()
    {
        if (this.drawing == null || this.Active is not { } id)
            return;
        this.drawing.Stop(this.End(id));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The tool drawing now stops being it; true when what it drew goes (it keeps only until released).</summary>
    bool End(string id)
    {
        var discard = (this.Find(id)?.Keep ?? DrawKeep.UntilReleased) == DrawKeep.UntilReleased;
        this.Active = null;
        this.IsHeld = false;
        this.stoppedAt = this.time.GetUtcNow();
        this.kept |= !discard && this.drewSinceStart;
        this.drewSinceStart = false;
        return discard;
    }

    /// <summary>Takes away everything drawn, by every tool; drawing goes on if it was.</summary>
    public void Clear()
    {
        if (this.drawing == null)
            return;
        this.drawing.Clear();
        this.kept = false;
        this.drewSinceStart = false;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void Begin(string id, bool held)
    {
        if (this.drawing == null || this.Find(id) is not { On: true } tool)
            return;
        // Another tool drawing ends first, what it drew kept or taken away as it says.
        if (this.Active is { } other && other != id)
            this.drawing.Stop(this.End(other));
        this.Active = id;
        this.IsHeld = held;
        this.drawing.Start(tool.Type, tool.Style);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnDrawn()
    {
        var before = this.HasDrawing;
        this.drewSinceStart = true;
        if (!before)
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // The tools
    // ---------------------------------------------------------------------------------------------

    /// <summary>Adds a tool of a kind, on, in a colour that kind doesn't have yet. Its id is never one another tool has.</summary>
    public DrawToolEntry Add(DrawTool kind)
    {
        var tools = this.Tools;
        var prefix = kind.ToString().ToLowerInvariant();
        var ids = tools.Select(t => t.Id).ToHashSet();
        var id = Enumerable.Range(2, tools.Count + 1).Select(n => $"{prefix}-{n}").First(i => !ids.Contains(i));
        var used = tools.Where(t => t.Type == kind).Select(t => t.Colour.ToArgbHex()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var colour = NewColours.Select(Color.FromArgb).FirstOrDefault(c => !used.Contains(c.ToArgbHex())) ?? DrawStyle.Default.Colour;
        var tool = new DrawToolEntry(id, kind, colour, DrawStyle.Default.Width, "", DrawKeep.UntilReleased, true);
        this.settings.Tools = [.. tools, tool];
        return tool;
    }

    /// <summary>Removes a tool that was added; the four first ones are only ever turned off.</summary>
    public void Remove(string id)
    {
        if (this.Find(id) is not { IsDefault: false })
            return;
        this.settings.Tools = this.Tools.Where(t => t.Id != id).ToList();
    }

    /// <summary>Changes a tool (its colour, line, key, keep, or whether it's on); it stays so across restarts.</summary>
    public void Update(string id, Func<DrawToolEntry, DrawToolEntry> change)
        => this.settings.Tools = this.Tools.Select(t => t.Id == id ? change(t) with { Id = id } : t).ToList();

    /// <summary>Turns Clear on or off; it stays so across restarts.</summary>
    public void SetClearOn(bool on) => this.settings.DrawClearOn = on;

    void SettingChanged(string name)
    {
        switch (name)
        {
            case nameof(DrawSettings.DrawTools):
                if (this.Active is { } id && this.Find(id) is { On: true } tool)
                    // What it draws next is in its new colour and line; what it drew keeps its own.
                    this.drawing?.Start(tool.Type, tool.Style);
                else if (this.Active != null)
                    this.Stop();
                this.FollowKeys();
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(DrawSettings.DrawClearOn):
            case nameof(DrawSettings.DrawClearKey):
                this.FollowKeys();
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Keys
    // ---------------------------------------------------------------------------------------------

    /// <summary>Every owner Draw has: each tool's, and Clear's.</summary>
    IEnumerable<string> Owners => this.Tools.Select(t => KeyOwner(t.Id)).Append(ClearOwner);

    /// <summary>The head can watch keys in other apps.</summary>
    public bool HasKeys => this.key != null;

    /// <summary>The system lets Notcho see keys pressed in other apps (Accessibility on a Mac).</summary>
    public bool IsTrusted => this.key?.IsTrusted == true;

    public void RequestTrust() => this.key?.RequestTrust();

    /// <summary>The keys the head offers.</summary>
    public IReadOnlyList<KeyBinding> Bindings => (this.key?.Bindings ?? []).Select(KeyBinding.Find).OfType<KeyBinding>().ToList();

    /// <summary>The key an owner has (a tool's, or Clear's), or empty.</summary>
    public string KeyFor(string owner) => owner == ClearOwner
        ? this.settings.DrawClearKey
        : this.Tools.FirstOrDefault(t => KeyOwner(t.Id) == owner)?.Key ?? "";

    /// <summary>Gives an owner a key (a <see cref="KeyBinding"/> name), or none with an empty one.</summary>
    public void SetKey(string owner, string binding)
    {
        if (owner == ClearOwner)
            this.settings.DrawClearKey = binding;
        else if (owner.StartsWith(OwnerPrefix, StringComparison.Ordinal))
            this.Update(owner[OwnerPrefix.Length..], t => t with { Key = binding });
    }

    /// <summary>
    /// The keys an owner can't have: another of Draw's own (on or off, so turning a tool back on never finds its key gone),
    /// and any another feature watches now (Dictation's, Capture's, the Menu Bar's).
    /// </summary>
    public IReadOnlySet<string> TakenFrom(string owner)
    {
        var mine = this.Owners.Where(o => o != owner).Select(this.KeyFor);
        var others = (this.key?.Watched ?? new Dictionary<string, string>()).Where(w => !w.Key.StartsWith(OwnerPrefix, StringComparison.Ordinal)).Select(w => w.Value);
        return mine.Concat(others).Where(k => k.Length > 0).ToHashSet();
    }

    bool IsOn(string owner) => owner == ClearOwner ? this.ClearOn : this.Tools.Any(t => t.On && KeyOwner(t.Id) == owner);

    /// <summary>The key an owner's setting names, if the head offers it.</summary>
    string? Binding(string owner)
    {
        var found = KeyBinding.Find(this.KeyFor(owner));
        return found != null && this.key?.Bindings.Contains(found.Name) == true ? found.Name : null;
    }

    /// <summary>
    /// The key of each owner that's on watched as Settings has it, and any other let go (a tool off or removed keeps its key
    /// in Settings for when it's back). Public so Settings can try again once Accessibility may have been allowed.
    /// </summary>
    public void FollowKeys()
    {
        if (this.key == null || !this.started)
            return;
        var wanted = this.Owners
            .Where(this.IsOn)
            .Select(o => (Owner: o, Binding: this.Binding(o)))
            .Where(o => o.Binding != null)
            .ToDictionary(o => o.Owner, o => o.Binding!);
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
                this.logger.LogInformation("Draw: {Owner}'s key isn't allowed yet", owner);
        }
    }

    void OnKey(GlobalKeyEventArgs e)
    {
        if (!this.watching.Contains(e.Owner))
            return;
        var id = e.Owner == ClearOwner ? null : e.Owner[OwnerPrefix.Length..];
        switch (e.Event)
        {
            case GlobalKeyEvent.Down when id != null:
                this.Begin(id, held: true);
                break;
            case GlobalKeyEvent.Up when id != null && this.IsHeld && this.Active == id:
                this.Stop();
                break;
            case GlobalKeyEvent.Down when id == null:
                this.Clear();
                break;
            // Esc goes to every owner watching: only the first of Draw's hears it. The overlay hears it too while drawing, and
            // may have stopped already: the same press doesn't clear as well.
            case GlobalKeyEvent.Escape when e.Owner == this.FirstWatched():
                if (this.Active != null)
                    this.Stop();
                else if (this.HasDrawing && this.time.GetUtcNow() - this.stoppedAt > SamePress)
                    this.Clear();
                break;
        }
    }

    string? FirstWatched()
    {
        var watched = this.key?.Watched ?? new Dictionary<string, string>();
        return this.Owners.FirstOrDefault(watched.ContainsKey);
    }
}
