using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>
/// Drawing on the screen while presenting: the head's <see cref="IScreenDrawing"/> started with one of the tools and
/// stopped again, from a tool's key (drawing while it's held), from the notch's buttons (drawing until a right click or
/// Esc), what it drew taken away when it stops or kept until it's cleared, as that tool says; and Clear, from its one key
/// or the notch. Tools are the person's own list: several of a kind, each with its own colour, line, key and keep. The
/// pointer tools (spotlight, magnifier, laser) start and stop the same way but leave nothing behind, as does the ruler,
/// which takes drags to measure them; their keys can be held or pressed on and off (<see cref="PressRules"/>), and the magnifier can be pinned in place, its zoom and lens as
/// scrolled over it kept for next time. And showing keys and clicks: while it's on, every shortcut pressed is shown in a
/// pill and every click with a ring, for demos and recordings. Finding the pointer is a tool too, but a press plays it
/// once (rings closing in on the pointer) and it's never the tool drawing. Each key presses Draw's own action
/// (<see cref="DrawActions"/>: <c>draw.tool</c> with the tool, or <c>draw.clear</c>) through a <see cref="DeckPress"/>, as a
/// Deck key presses it, so the rules for holding, toggling, pinning and tapping are <see cref="PressRules"/>' alone.
/// </summary>
[Singleton]
public sealed class DrawService : IChipLifecycle
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Draw";
    /// <summary>Clear's key owner with <see cref="IGlobalKey"/>; each tool's is <see cref="KeyOwner(string)"/>.</summary>
    public const string ClearOwner = "Draw.Clear";
    /// <summary>Showing keys' owner with <see cref="IGlobalKey.WatchAll"/>: it has no key of its own, it sees them all.</summary>
    public const string InputOwner = "Draw.ShowInput";
    const string OwnerPrefix = "Draw.";

    /// <summary>
    /// The kinds of tool there are, in the order Settings offers to add them: the four drawing ones every Notcho starts
    /// with, then the pointer tools and the ruler, which are only there once they're added.
    /// </summary>
    public static readonly IReadOnlyList<DrawTool> Kinds =
        [DrawTool.Pen, DrawTool.Circle, DrawTool.Arrow, DrawTool.Rectangle, DrawTool.Highlighter, DrawTool.Steps, DrawTool.Text, DrawTool.Blur, DrawTool.Spotlight, DrawTool.Magnifier, DrawTool.Laser, DrawTool.Locate, DrawTool.Ruler, DrawTool.Confetti, DrawTool.Nachos, DrawTool.Fireworks];

    /// <summary>Esc heard by the overlay and by the keys within this is one press.</summary>
    static readonly TimeSpan SamePress = TimeSpan.FromMilliseconds(400);

    /// <summary>The colours a new tool is given: the first its kind doesn't have yet, so a second arrow is told apart at once.</summary>
    static readonly string[] NewColours = ["#FF3B30", "#0A84FF", "#FFD60A", "#30D158", "#FF9F0A", "#FF375F", "#FFFFFF", "#000000"];

    readonly IScreenDrawing? drawing;
    readonly IGlobalKey? key;
    readonly IScreenCapture? capture;
    /// <summary>What plays the celebration tools (the decorations); null where nothing can, and the tools aren't offered.</summary>
    readonly ICelebrationPlayer? celebrations;
    /// <summary>What asks for the text tool's words; null in tests that don't, where the tool doesn't start.</summary>
    readonly IDrawTextAsk? texts;
    /// <summary>The words each text tool last wrote, by its id: asked for again with them, and drawn with them.</summary>
    readonly Dictionary<string, string> written = [];
    readonly DrawSettings settings;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly TimeProvider time;
    /// <summary>The owners watched now, so a tool turned off or removed has its key let go.</summary>
    readonly HashSet<string> watching = [];
    /// <summary>Each watched key's presses, by its owner: what it holds, and how it was last pressed.</summary>
    readonly Dictionary<string, DeckPress> presses = [];
    /// <summary>The actions the keys press: the Deck's own, without the words it lists them with.</summary>
    readonly DeckAction toolAction;
    readonly DeckAction clearAction;
    /// <summary>The magnifier's zoom and lens as scrolled over it while it shows, kept on the tool once it stops.</summary>
    (string Id, DrawStyle Style)? scrolled;
    /// <summary>The pill's text as shortcuts come, counting one pressed again.</summary>
    readonly KeyPill pill = new();
    DateTimeOffset stoppedAt = DateTimeOffset.MinValue;
    /// <summary>Something was drawn since the tool drawing now started: it goes or stays when that tool stops.</summary>
    bool drewSinceStart;
    /// <summary>Something drawn by a tool that's stopped is still on the screen.</summary>
    bool kept;
    bool started;

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public DrawService(IEnumerable<IScreenDrawing> drawings, IEnumerable<IGlobalKey> keys, IEnumerable<IScreenCapture> captures, DrawSettings settings, IDispatcher dispatcher, ILogger<DrawService> logger, TimeProvider? time = null, GuideMarks? guide = null, IEnumerable<ICelebrationPlayer>? celebrations = null, IEnumerable<IDrawTextAsk>? texts = null)
    {
        this.texts = texts?.FirstOrDefault();
        this.guide = guide;
        this.celebrations = celebrations?.FirstOrDefault(c => c.CanPlay);
        this.drawing = drawings.FirstOrDefault();
        this.key = keys.FirstOrDefault();
        // Only asked whether the screen may be seen, for the magnifier: the head's overlay does its own looking.
        this.capture = captures.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
        this.toolAction = DrawActions.Tool(this, DrawActionWords.None);
        this.clearAction = DrawActions.Clear(this, DrawActionWords.None);
    }

    /// <summary>
    /// How a tool's key (or any trigger of <c>draw.tool</c>) is pressed, by its kind: played or asked for on a tap (finding
    /// the pointer, the celebrations, the text tool), held or toggled and pinned (the magnifier), held or toggled (the other
    /// pointer tools and the ruler), or held to draw.
    /// </summary>
    public static DeckPressStyle PressStyleOf(DrawTool kind)
    {
        if (kind.PlaysOnce() || kind.AsksFirst())
            return DeckPressStyle.TapOnUp;
        if (kind.Pins())
            return DeckPressStyle.HoldTapPins;
        return kind.LeavesNothing() ? DeckPressStyle.HoldOrToggle : DeckPressStyle.Held;
    }

    /// <summary>A tool's owner with <see cref="IGlobalKey"/>, by its id.</summary>
    public static string KeyOwner(string id) => OwnerPrefix + id;

    /// <summary>The head can draw on the screen (macOS, Windows).</summary>
    public bool IsSupported => this.drawing != null;

    /// <summary>Every drawing tool, on or off, in the tab's order.</summary>
    public IReadOnlyList<DrawToolEntry> Tools => this.settings.Tools;

    /// <summary>The tools turned on that can be used here: in the tab, their keys watched.</summary>
    public IReadOnlyList<DrawToolEntry> ToolsOn => this.Tools.Where(t => t.On && this.Offers(t.Type)).ToList();

    /// <summary>The kinds Settings offers to add here: every one, but the celebrations only where something plays them.</summary>
    public IReadOnlyList<DrawTool> KindsHere => Kinds.Where(this.Offers).ToList();

    /// <summary>A kind can be used here: the celebrations need something to play them.</summary>
    public bool Offers(DrawTool kind) => !kind.IsCelebration() || this.celebrations != null;

    /// <summary>Clear is turned on: in the tab, its key watched.</summary>
    public bool ClearOn => this.settings.DrawClearOn;

    /// <summary>The id of the tool drawing now: the overlay has the mouse. Null while it doesn't.</summary>
    public string? Active { get; private set; }

    /// <summary>Drawing was started by holding a tool's key, so letting it go stops it.</summary>
    public bool IsHeld { get; private set; }

    /// <summary>The magnifier showing now is left where it is while the pointer moves on.</summary>
    public bool IsPinned { get; private set; }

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
        this.drawing.Restyled += (_, style) => this.dispatcher.Dispatch(() => this.OnRestyled(style));
        this.key?.Changed += (_, e) => this.OnKey(e);
        this.key?.Typed += (_, stroke) => this.OnTyped(stroke);
        this.settings.Changed += (_, name) => this.SettingChanged(name);
        this.MoveCelebrations();
        this.FollowKeys();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        // A zoom scrolled to is kept, as it is when the tool stops.
        if (this.Active is { } id)
            this.End(id);
        foreach (var owner in this.watching)
            this.key?.Stop(owner);
        this.watching.Clear();
        this.key?.StopAll(InputOwner);
        this.IsShowingKeys = false;
        this.drawing?.ShowInput(false);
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

    /// <summary>
    /// A press of a tool that isn't held (a Deck key, a tap of its trigger): one that plays once plays, the text tool asks
    /// for its words, and any other starts or stops as the tab's button does.
    /// </summary>
    public void Press(string id)
    {
        if (this.Find(id) is { } tool && (tool.Type.PlaysOnce() || tool.Type.AsksFirst()))
            this.Start(id);
        else
            this.Toggle(id);
    }

    /// <summary>
    /// A tool held from its trigger's way down: it draws (or, for a pointer tool pressed on and off, shows) until the hold
    /// ends, when it stops if it's still the tool drawing and still held or toggled.
    /// </summary>
    public Task<IAsyncDisposable> HoldAsync(string id)
    {
        var toggles = this.Find(id) is { LeavesNothing: true, Toggles: true };
        this.Begin(id, held: !toggles);
        return DeckHold.Of(() =>
        {
            if (this.Active == id && (this.IsHeld || toggles))
                this.Stop();
        });
    }

    /// <summary>
    /// Esc: a celebration playing goes, a tool drawing stops, and only a later press clears what's drawn. Heard twice for
    /// one press (the overlay's own watch and the keys), it still does only one of them.
    /// </summary>
    public void Escape()
    {
        // A celebration playing goes too: Esc takes away whatever's on the screen.
        this.celebrations?.Stop();
        if (this.Active != null)
            this.Stop();
        else if (this.HasDrawing && this.time.GetUtcNow() - this.stoppedAt > SamePress)
            this.Clear();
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
        this.IsPinned = false;
        this.stoppedAt = this.time.GetUtcNow();
        this.kept |= !discard && this.drewSinceStart;
        this.drewSinceStart = false;
        // Kept once it stops rather than at every notch of the wheel: the next time starts where this one left off.
        if (this.scrolled is { } s && s.Id == id)
            this.Update(id, t => t with { Width = s.Style.Width, Lens = s.Style.Lens });
        this.scrolled = null;
        return discard;
    }

    /// <summary>
    /// Leaves the magnifier showing now where it is while the pointer moves on, or has it follow the pointer again. Only
    /// the magnifier pins; clicks and scrolling go through to the app below while it's pinned, and Esc puts it away.
    /// </summary>
    public void Pin(bool pinned)
    {
        if (this.drawing == null || this.Active is not { } id || this.Find(id) is not { } tool || !tool.Type.Pins() || this.IsPinned == pinned)
            return;
        this.IsPinned = pinned;
        this.drawing.Pin(pinned);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The magnifier showing now was scrolled over: its zoom or lens changed, to be kept when it stops.</summary>
    void OnRestyled(DrawStyle style)
    {
        if (this.Active is { } id && this.Find(id) is { Type: DrawTool.Magnifier })
            this.scrolled = (id, style);
    }

    /// <summary>A tool's style as the overlay should have it now: the magnifier's as scrolled to, while it shows.</summary>
    DrawStyle StyleOf(DrawToolEntry tool)
    {
        var style = this.scrolled is { } s && s.Id == tool.Id ? tool.Style with { Width = s.Style.Width, Lens = s.Style.Lens } : tool.Style;
        return tool.Type.AsksFirst() ? style with { Text = this.written.GetValueOrDefault(tool.Id) } : style;
    }

    /// <summary>An audience's reaction floating up a display (see <see cref="DrawReactions"/>); nothing for a head without the overlay.</summary>
    public void React(string glyph, string? displayId) => this.drawing?.React(glyph, displayId);

    /// <summary>The words a text tool last wrote; null before it's written any.</summary>
    public string? WrittenBy(string id) => this.written.GetValueOrDefault(id);

    /// <summary>
    /// Takes away everything drawn, by every tool, and a spotlight, loupe, laser or ruler showing now, which is all such a
    /// tool has on the screen; a drawing tool goes on drawing.
    /// </summary>
    public void Clear()
    {
        if (this.drawing == null)
            return;
        if (this.Active is { } id && this.Find(id) is { LeavesNothing: true })
            this.drawing.Stop(this.End(id));
        this.drawing.Clear();
        this.kept = false;
        this.drewSinceStart = false;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void Begin(string id, bool held)
    {
        if (this.drawing == null || this.Find(id) is not { On: true } tool)
            return;
        // The text tool asks what to write first (the last words to start with), and starts once they're added.
        if (tool.Type.AsksFirst())
        {
            this.texts?.Ask(this.written.GetValueOrDefault(id), words => this.dispatcher.Dispatch(() =>
            {
                this.written[id] = words;
                this.Write(id);
            }));
            return;
        }
        // A celebration, played over everything by the decorations, whatever's drawing; nothing where nothing plays them.
        if (tool.Type.Celebration() is { } kind)
        {
            if (this.celebrations == null)
                return;
            this.celebrations.Play(kind);
            Usage.Action("draw.celebrate", ("kind", kind.ToString()));
            this.guide?.Mark(DrawGuide.Drew);
            return;
        }
        // Finding the pointer plays once and is never the tool drawing: whatever is drawing carries on under it.
        if (tool.Type.PlaysOnce())
        {
            this.drawing.Locate(tool.Style);
            Usage.Action("draw.locate");
            this.guide?.Mark(DrawGuide.Drew);
            return;
        }
        // A loupe that can't see the screen would show only the desktop's picture: the tab and Settings say what it needs.
        // A blur that can't see the screen would hide nothing.
        if (tool.Type.SeesScreen() && !this.CanMagnify)
        {
            this.logger.LogInformation("Draw: {Tool} needs Screen Recording", tool.Type);
            return;
        }
        // Another tool drawing ends first, what it drew kept or taken away as it says.
        if (this.Active is { } other && other != id)
            this.drawing.Stop(this.End(other));
        this.Active = id;
        this.IsHeld = held;
        this.drawing.Start(tool.Type, this.StyleOf(tool));
        this.guide?.Mark(DrawGuide.Drew);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The text tool starts (or carries on) with its words, a click putting them where it is.</summary>
    void Write(string id)
    {
        if (this.drawing == null || this.Find(id) is not { On: true } tool)
            return;
        if (this.Active is { } other && other != id)
            this.drawing.Stop(this.End(other));
        this.Active = id;
        this.IsHeld = false;
        this.drawing.Start(tool.Type, this.StyleOf(tool));
        Usage.Action("draw.text");
        this.guide?.Mark(DrawGuide.Drew);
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

    /// <summary>
    /// Adds a tool of a kind, on, in a colour that kind doesn't have yet and at its kind's own size. Its id is
    /// <c>&lt;kind&gt;-&lt;n&gt;</c>, never one another tool has: from 2 for a kind every Notcho starts with (its first is
    /// plain <c>arrow</c>), from 1 for a pointer tool or the ruler, which have none to start with.
    /// </summary>
    public DrawToolEntry Add(DrawTool kind)
    {
        var tools = this.Tools;
        var prefix = kind.ToString().ToLowerInvariant();
        var ids = tools.Select(t => t.Id).ToHashSet();
        var first = DrawToolEntry.Defaults.Any(d => d.Type == kind) ? 2 : 1;
        var id = Enumerable.Range(first, tools.Count + 1).Select(n => $"{prefix}-{n}").First(i => !ids.Contains(i));
        var used = tools.Where(t => t.Type == kind).Select(t => t.Colour.ToArgbHex()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var colour = NewColours.Select(Color.FromArgb).FirstOrDefault(c => !used.Contains(c.ToArgbHex())) ?? DrawStyle.Default.Colour;
        var keep = kind.KeepsUntilCleared() ? DrawKeep.UntilCleared : DrawKeep.UntilReleased;
        var tool = new DrawToolEntry(id, kind, colour, PointerTools.Size(kind).Default, "", keep, true);
        this.settings.Tools = [.. tools, tool];
        return tool;
    }

    /// <summary>
    /// The keys the celebrations had in the decorations before they were Draw's tools, each made a tool here with its key,
    /// once (<see cref="DrawSettings.DrawCelebrationsMoved"/>): someone who played confetti with a key still does.
    /// </summary>
    void MoveCelebrations()
    {
        if (this.celebrations == null || this.settings.DrawCelebrationsMoved)
            return;
        foreach (var (kind, key) in this.celebrations.GiveUpKeys())
        {
            var tool = this.Add(kind.Tool());
            this.Update(tool.Id, t => t with { Key = key });
        }
        this.settings.DrawCelebrationsMoved = true;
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
                    this.drawing?.Start(tool.Type, this.StyleOf(tool));
                else if (this.Active != null)
                    this.Stop();
                this.FollowKeys();
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(DrawSettings.DrawClearOn):
            case nameof(DrawSettings.DrawClearKey):
            case nameof(DrawSettings.DrawShowInput):
                this.FollowKeys();
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The magnifier, and showing keys and clicks
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The magnifier can see the screen under it: the system lets Notcho see other apps' windows (Screen Recording on a
    /// Mac; nothing to allow on Windows).
    /// </summary>
    public bool CanMagnify => this.capture == null || this.capture.Permission == CapturePermission.Granted;

    /// <summary>A magnifier is on but can't see the screen yet: the tab and Settings say so, with a way to allow it.</summary>
    public bool MagnifierNeedsAccess => !this.CanMagnify && this.ToolsOn.Any(t => t.Type.SeesScreen());

    /// <summary>What needs to see the screen and can't is only a blur: the tab says so in a blur's words.</summary>
    public bool OnlyBlurNeedsAccess => this.MagnifierNeedsAccess && !this.ToolsOn.Any(t => t.Type == DrawTool.Magnifier);

    /// <summary>What the system calls the setting that lets the magnifier see the screen, where it has one.</summary>
    public string? MagnifierAccessName => this.capture?.PermissionSettingsName;

    /// <summary>Asks for Screen Recording: the system's prompt the first time, its settings once it's been refused.</summary>
    public async Task RequestMagnifierAccessAsync()
    {
        if (this.capture == null)
            return;
        if (this.capture.Permission == CapturePermission.Denied)
            this.capture.OpenPermissionSettings();
        else
            await this.capture.RequestPermissionAsync();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keys and clicks are shown on the screen, as Settings has it.</summary>
    public bool ShowInputOn => this.settings.DrawShowInput;

    /// <summary>Keys pressed anywhere are being handed on to be shown (on a Mac, once Accessibility allows it).</summary>
    public bool IsShowingKeys { get; private set; }

    /// <summary>Turns showing keys and clicks on or off; it stays so across restarts.</summary>
    public void SetShowInput(bool on) => this.settings.DrawShowInput = on;

    /// <summary>The overlay shows clicks and the keys are handed on while it's on, and neither while it's off.</summary>
    void FollowInput()
    {
        if (this.drawing == null || !this.started)
            return;
        var on = this.ShowInputOn;
        this.drawing.ShowInput(on);
        if (on && !this.IsShowingKeys)
        {
            this.IsShowingKeys = this.key?.WatchAll(InputOwner) == true;
            if (!this.IsShowingKeys)
                this.logger.LogInformation("Draw: keys can't be shown yet");
        }
        else if (!on && this.IsShowingKeys)
        {
            this.key?.StopAll(InputOwner);
            this.IsShowingKeys = false;
        }
    }

    /// <summary>A key pressed anywhere: shown in the pill when it's a shortcut or a key that types nothing, never typing.</summary>
    void OnTyped(KeyStroke stroke)
    {
        if (this.drawing == null || !this.ShowInputOn || !KeyStrokes.IsWorthShowing(stroke))
            return;
        this.drawing.ShowKeys(this.pill.Press(KeyStrokes.Label(stroke, OperatingSystem.IsMacOS()), this.time.GetUtcNow()));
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

    bool IsOn(string owner) => owner == ClearOwner ? this.ClearOn : this.ToolsOn.Any(t => KeyOwner(t.Id) == owner);

    /// <summary>The key an owner's setting names, if the head offers it.</summary>
    string? Binding(string owner)
    {
        var found = KeyBinding.Find(this.KeyFor(owner));
        return found != null && this.key?.Bindings.Contains(found.Name) == true ? found.Name : null;
    }

    /// <summary>
    /// The key of each owner that's on watched as Settings has it, and any other let go (a tool off or removed keeps its key
    /// in Settings for when it's back), and showing keys and clicks as Settings has it. Public so Settings can try again
    /// once Accessibility may have been allowed.
    /// </summary>
    public void FollowKeys()
    {
        this.FollowInput();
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
        var press = this.PressOf(e.Owner);
        switch (e.Event)
        {
            case GlobalKeyEvent.Down:
                _ = press.DownAsync();
                break;
            case GlobalKeyEvent.Up:
                _ = press.UpAsync();
                break;
            case GlobalKeyEvent.OtherKey:
                _ = press.OtherKeyAsync();
                break;
            // Esc goes to every owner watching: only the first of Draw's hears it. The overlay hears it too while drawing, and
            // may have stopped already: the same press doesn't clear as well. Every key's own hold is called off.
            case GlobalKeyEvent.Escape:
                if (e.Owner == this.FirstWatched())
                    this.Escape();
                _ = press.CallOffAsync();
                break;
        }
    }

    /// <summary>An owner's presses: Clear's of <c>draw.clear</c>, a tool's of <c>draw.tool</c> with that tool.</summary>
    DeckPress PressOf(string owner)
    {
        if (!this.presses.TryGetValue(owner, out var press))
        {
            press = owner == ClearOwner
                ? new DeckPress(this.clearAction, DrawActions.ClearKey, this.time, this.logger)
                : new DeckPress(this.toolAction, DrawActions.KeyFor(owner[OwnerPrefix.Length..]), this.time, this.logger);
            this.presses[owner] = press;
        }
        return press;
    }

    string? FirstWatched()
    {
        var watched = this.key?.Watched ?? new Dictionary<string, string>();
        return this.Owners.FirstOrDefault(watched.ContainsKey);
    }
}

/// <summary>Draw's Get started steps, by id (stored once done: never renamed).</summary>
public static class DrawGuide
{
    /// <summary>A tool started drawing.</summary>
    public const string Drew = "draw.draw";
}
