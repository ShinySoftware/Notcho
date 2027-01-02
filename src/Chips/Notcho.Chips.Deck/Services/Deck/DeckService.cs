using System.Text.Json;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Deck.Server;
using Notcho.Views;

namespace Notcho.Services.Deck;

/// <summary>A key's (or dial's) live state: on or off, whether it can run, a live label, and a live value drawn in place of its icon.</summary>
public readonly record struct DeckKeyStatus(bool IsActive, bool Enabled, string? LabelOverride, string? Value = null);

/// <summary>
/// The deck: its layout, what each key looks like and does, and pressing them - from the notch and, through
/// <see cref="IDeckKeys"/>, from phones. Lives on the main thread; the server's calls are marshalled onto it.
/// </summary>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only as <see cref="IDeckKeys"/>.</remarks>
[Singleton(AsSelf = true)]
public sealed class DeckService : IDeckKeys
{
    static readonly ActionLook FolderLook = new(DeckCatalog.Icon("folder"), null, DeckStyle.DefaultTrackColor, false);
    static readonly ActionLook BackLook = new(DeckCatalog.Icon("arrow-left", "chevron-left"), null, DeckStyle.DefaultTrackColor, false);
    static readonly ActionLook MissingLook = new(DeckCatalog.Icon("help", "info"), null, DeckStyle.DefaultTrackColor, false);
    static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp"];
    const long MaxImageBytes = 4 * 1024 * 1024;

    readonly DeckSettings settings;
    readonly DeckCatalog catalog;
    readonly IDispatcher dispatcher;
    readonly ILogger<DeckService> logger;
    readonly DeckServiceLocalized l;
    readonly HashSet<string> pressing = [];
    readonly Dictionary<(string Holder, string Key), DeckPress> held = new();
    readonly Dictionary<string, StateEvent> states = new();
    readonly Dictionary<string, DialEvent> dialValues = new();
    /// <summary>Key images read, by file, with when the file last changed: one entry a file however often it's rewritten.</summary>
    readonly Dictionary<string, (long Written, DeckFile Image)> imageCache = new();
    volatile DeckView view;
    /// <summary>Image ids the current view hands out, to the files they're read from. Replaced, never changed.</summary>
    volatile IReadOnlyDictionary<string, string> images = new Dictionary<string, string>();
    string? savedJson;
    long revision;

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public DeckService(DeckSettings settings, DeckCatalog catalog, IChipHost chips, IDispatcher dispatcher, ILogger<DeckService> logger, Notcho.Services.Deck.DeckServiceLocalized l, GuideMarks? guide = null)
    {
        this.guide = guide;
        this.l = l;
        this.settings = settings;
        this.catalog = catalog;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.Layout = this.Load();
        this.view = this.BuildView();
        this.Refresh();

        catalog.Changed += (_, _) => this.Refresh();
        // The starting deck's newer keys come from the other chips, which may still be starting: it's finished (or a
        // changed deck topped up) once they all have.
        if (chips.IsStarted)
            this.CatchUpWithChips();
        else
            chips.Started += (_, _) => dispatcher.Dispatch(this.CatchUpWithChips);
        settings.Changed += (_, key) =>
        {
            // A restored backup (or another window) changed it: read it again.
            if (key == nameof(DeckSettings.DeckLayout) && settings.DeckLayout != this.savedJson)
            {
                this.Layout = this.Load();
                this.LayoutReplaced();
            }
        };
    }

    public DeckLayout Layout { get; private set; }

    public DeckCatalog Catalog => this.catalog;

    public string ComputerName { get; } = Environment.MachineName.Replace(".local", "", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder the notch's Deck tab shows; null for the root.</summary>
    public string? NotchFolderId { get; private set; }

    /// <summary>The notch's Deck tab is in edit mode: keys move instead of running, and the panel stays open.</summary>
    public bool NotchEditing { get; private set; }

    /// <summary>The layout changed (or the notch's folder or edit mode): views built from it are built again.</summary>
    public event EventHandler? LayoutChanged;

    /// <summary>A key's or dial's state, or whether it's being pressed, changed: drawn again in place.</summary>
    public event EventHandler<string>? KeyChanged;

    /// <summary>A dial's value, range or text changed.</summary>
    public event EventHandler<DialEvent>? DialChanged;

    /// <summary>For the phones (see <see cref="IDeckKeys"/>).</summary>
    public event EventHandler<DeckHostEvent>? Changed;

    DeckLayout Load()
    {
        this.savedJson = this.settings.DeckLayout;
        if (this.savedJson == null)
            return DeckDefaults.Create(this.catalog);
        try
        {
            return DeckLayoutEditor.Normalize(JsonSerializer.Deserialize(this.savedJson, DeckJson.Default.DeckLayout));
        }
        catch (JsonException ex)
        {
            this.logger.LogError(ex, "The deck's layout couldn't be read; starting from the default");
            return DeckDefaults.Create(this.catalog);
        }
    }

    /// <summary>
    /// Once every chip has started, so their keys are known: a deck never changed is made again with all of them (it was
    /// made before they were in); a changed one, once per new starting deck, gets the keys the starting deck has gained in
    /// its More and Presentation folders' empty slots (see <see cref="DeckDefaults.TopUp"/>), saved if any went in.
    /// </summary>
    void CatchUpWithChips()
    {
        if (this.settings.DeckLayout == null)
        {
            this.Layout = DeckDefaults.Create(this.catalog);
            this.LayoutReplaced();
            return;
        }
        if (this.settings.DeckDefaultsVersion >= DeckDefaults.Version)
            return;
        var topped = DeckDefaults.TopUp(this.Layout, this.catalog);
        if (ReferenceEquals(topped, this.Layout))
            this.settings.DeckDefaultsVersion = DeckDefaults.Version;
        else
            this.Save(topped);
    }

    /// <summary>Saves a changed layout, and tells the notch and the phones.</summary>
    public void Save(DeckLayout layout)
    {
        this.Layout = DeckLayoutEditor.Normalize(layout);
        this.savedJson = JsonSerializer.Serialize(this.Layout, DeckJson.Default.DeckLayout);
        this.settings.DeckLayout = this.savedJson;
        // Made from today's starting deck, or by hand since: a key taken away now isn't put back by a top-up.
        this.settings.DeckDefaultsVersion = DeckDefaults.Version;
        // Changed again since a reset: there's no going back to before it (a reset sets it again after this).
        this.settings.DeckLayoutBeforeReset = null;
        this.LayoutReplaced();
    }

    /// <summary>Back to the deck Notcho starts with, keeping the deck it replaces for <see cref="UndoReset"/>.</summary>
    public void Reset()
    {
        // Reset again before changing anything: Undo still goes back to the deck from before the first reset.
        var before = this.settings.DeckLayoutBeforeReset ?? this.savedJson;
        this.Save(DeckDefaults.Create(this.catalog));
        this.settings.DeckLayoutBeforeReset = before;
    }

    /// <summary>Whether there's a deck from before a reset to go back to.</summary>
    public bool CanUndoReset => this.settings.DeckLayoutBeforeReset != null;

    /// <summary>The deck from before the last reset, back as it was.</summary>
    public void UndoReset()
    {
        if (this.settings.DeckLayoutBeforeReset is not { } before)
            return;
        try
        {
            var layout = JsonSerializer.Deserialize(before, DeckJson.Default.DeckLayout);
            if (layout != null)
                this.Save(layout);
        }
        catch (JsonException ex)
        {
            this.logger.LogError(ex, "The deck from before the reset couldn't be read");
        }
        this.settings.DeckLayoutBeforeReset = null;
    }

    void LayoutReplaced()
    {
        if (this.Layout.Folder(this.NotchFolderId) == null)
            this.NotchFolderId = null;
        this.revision++;
        this.states.Clear();
        this.dialValues.Clear();
        this.catalog.StopSoundsExcept(this.Layout.AllKeys.Select(k => k.Id).ToHashSet());
        // The new layout's pictures are read afresh, and the old ones' don't pile up.
        lock (this.imageCache)
            this.imageCache.Clear();
        this.Refresh(raise: false);
        this.view = this.BuildView();
        this.LayoutChanged?.Invoke(this, EventArgs.Empty);
        this.Changed?.Invoke(this, DeckHostEvent.LayoutChanged);
    }

    public void OpenNotchFolder(string? folderId)
    {
        this.NotchFolderId = this.Layout.Folder(folderId) is { IsRoot: false } ? folderId : null;
        this.LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetNotchEditing(bool editing)
    {
        if (this.NotchEditing == editing)
            return;
        this.NotchEditing = editing;
        this.LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // How keys look
    // ---------------------------------------------------------------------------------------------

    public ActionLook LookOf(DeckKey key) => key.ActionId switch
    {
        DeckActionIds.Folder => FolderLook,
        DeckActionIds.Back => BackLook,
        _ => this.catalog.Action(key.ActionId)?.Look ?? MissingLook
    };

    public ActionLook LookOf(DeckDial dial) => this.catalog.Dial(dial.ActionId)?.Look ?? MissingLook;

    /// <summary>The key's Inactive face, with the action's picture (an app's icon) when the user chose no icon or picture.</summary>
    KeyFace InactiveOf(DeckKey key)
        => key.Inactive.Icon == null && key.Inactive.Image == null && this.catalog.Action(key.ActionId)?.Image(key) is { } path
            ? key.Inactive with { Image = path }
            : key.Inactive;

    public ResolvedFace FaceOf(DeckKey key, KeyState state, bool isActive)
        => KeyFaces.Resolve(this.InactiveOf(key), key.Active, key.Pressed, key.Label, this.LookOf(key), state, isActive);

    public ResolvedFace FaceOf(DeckDial dial, KeyState state, bool isActive)
        => KeyFaces.Resolve(dial.Inactive, dial.Active, dial.Pressed, dial.Label ?? this.catalog.Dial(dial.ActionId)?.Name, this.LookOf(dial), state, isActive);

    /// <summary>The face to draw now: Pressed while it's being pressed, Active while it's on.</summary>
    public ResolvedFace CurrentFace(DeckKey key)
    {
        var status = this.StatusOf(key);
        var state = this.IsPressing(key.Id) ? KeyState.Pressed : status.IsActive ? KeyState.Active : KeyState.Inactive;
        return this.FaceOf(key, state, status.IsActive);
    }

    public ResolvedFace CurrentFace(DeckDial dial)
    {
        var active = this.catalog.Dial(dial.ActionId)?.IsActive() == true;
        var state = this.IsPressing(dial.Id) ? KeyState.Pressed : active ? KeyState.Active : KeyState.Inactive;
        return this.FaceOf(dial, state, active);
    }

    public bool IsPressing(string id) => this.pressing.Contains(id);

    public DeckKeyStatus StatusOf(DeckKey key)
    {
        if (key.ActionId is DeckActionIds.Folder or DeckActionIds.Back)
            return new DeckKeyStatus(false, true, null);
        if (this.catalog.Action(key.ActionId) is not { } action)
            return new DeckKeyStatus(false, false, null);

        // Read for every key: only a stateful one is ever Active, but any can carry a live label or value (the slide keys'
        // "4 / 12", a city's time).
        var state = action.State(key);
        return new DeckKeyStatus(state.IsActive && action.Look.Stateful, this.WhyNot(action, key) == null, state.Label, state.Value);
    }

    /// <summary>Why a key can't run now, or null when it can. A multi action can run when every step can.</summary>
    public string? WhyNot(DeckAction? action, DeckKey? key = null)
    {
        if (action == null)
            return this.l.ActionMissing;
        if (action.NeedsScripts && !this.settings.DeckScriptsEnabled)
            return this.l.ScriptsOff;
        if (!action.IsAvailable)
            return this.l.CantDoThat;
        if (action.Id == DeckActionIds.Multi && key != null)
        {
            var steps = key.Steps.Select(s => this.catalog.Action(s.ActionId)).ToList();
            if (steps.Any(a => a == null || a.Id == DeckActionIds.Multi))
                return this.l.StepMissing;
            return steps.Select(a => this.WhyNot(a)).FirstOrDefault(reason => reason != null);
        }
        return null;
    }

    public DialEvent DialStateOf(DeckDial dial, string? source = null)
    {
        if (this.catalog.Dial(dial.ActionId) is not { } action)
            return new DialEvent(dial.Id, 0, 1, null, this.l.NotAvailable, false, source);
        var available = action.IsAvailable;
        // An endless wheel has no value: it reads what it's doing, and can be turned whenever it's available.
        if (action.IsRelative)
            return new DialEvent(dial.Id, 0, 1, null, available ? action.Reading() : this.l.NotAvailable, available, source);
        var value = available ? action.Value() : null;
        var min = action.Minimum();
        var max = Math.Max(action.Maximum(), min + 1e-6);
        var clamped = value is { } v ? Math.Clamp(v, min, max) : (double?)null;
        return new DialEvent(dial.Id, min, max, clamped, clamped is { } c ? action.Format(c) : available ? "—" : this.l.NotAvailable, available && clamped != null, source);
    }

    public double StepOf(DeckDial dial) => dial.Step is > 0 ? dial.Step.Value : this.catalog.Dial(dial.ActionId)?.DefaultStep ?? 1;

    /// <summary>Whether pressing the dial does anything.</summary>
    public bool HasPress(DeckDial dial)
    {
        var action = this.catalog.Dial(dial.ActionId);
        var press = dial.PressActionId ?? action?.DefaultPressActionId;
        return press == null ? action?.Press != null : press != DeckActionIds.None;
    }

    // ---------------------------------------------------------------------------------------------
    // Pressing
    // ---------------------------------------------------------------------------------------------

    public Task<PressResult> PressAsync(string id, string deviceId, CancellationToken cancellationToken)
        => this.dispatcher.DispatchAsync(() => this.PressAsync(id, (string?)deviceId));

    /// <summary>Presses a key or a dial; <paramref name="deviceId"/> is null for the notch.</summary>
    public async Task<PressResult> PressAsync(string id, string? deviceId = null)
    {
        if (deviceId != null)
            this.guide?.Mark(DeckGuide.PressedOnPhone);
        if (this.Layout.FindKey(id) is { } at)
        {
            var key = at.Folder.Keys[at.Slot]!;
            if (key.ActionId == DeckActionIds.Folder)
                return PressResult.Ok;
            Pressed(key.ActionId, deviceId);
            return await this.RunAsync(id, key, this.catalog.Action(key.ActionId));
        }

        if (this.Layout.FindDial(id) is { } dialAt)
        {
            var dial = dialAt.Folder.Dials[dialAt.Slot]!;
            var action = this.catalog.Dial(dial.ActionId);
            var press = dial.PressActionId ?? action?.DefaultPressActionId;
            if (press == DeckActionIds.None || (press == null && action?.Press == null))
                return new PressResult(PressStatus.Disabled, this.l.DialNoPress);
            Pressed(press ?? dial.ActionId, deviceId);
            if (press != null)
                return await this.RunAsync(id, new DeckKey { Id = dial.Id, ActionId = press }, this.catalog.Action(press));
            return await this.RunAsync(id, null, null, action!.Press);
        }

        return PressResult.NotFound;
    }

    /// <summary>
    /// Whether a phone holds <paramref name="key"/> rather than pressing it: its action has a hold, its style for this key
    /// isn't a tap, and it doesn't ask first (a confirmation comes before a press, never in the middle of a hold).
    /// </summary>
    bool IsHeld(DeckKey key)
        => !key.Confirm && this.catalog.Action(key.ActionId) is { Hold: not null } action && PressHow.Of(action, key).Style != DeckPressStyle.Tap;

    public Task<PressResult> KeyDownAsync(string id, string deviceId, string holder, CancellationToken cancellationToken)
        => this.dispatcher.DispatchAsync(() => this.KeyDownAsync(id, deviceId, holder));

    public Task KeyUpAsync(string id, string holder, bool lost)
        => this.dispatcher.DispatchAsync(() => this.LetGoAsync(id, holder, lost));

    /// <summary>
    /// A phone's held key went down (<paramref name="holder"/> is its connection): its action's press begun through a
    /// <see cref="DeckPress"/> of its own, as a key on the keyboard's is, refused for the reasons a press is. A key whose
    /// action is no longer held is pressed, a tap.
    /// </summary>
    async Task<PressResult> KeyDownAsync(string id, string deviceId, string holder)
    {
        this.guide?.Mark(DeckGuide.PressedOnPhone);
        if (this.Layout.FindKey(id) is not { } at)
            return PressResult.NotFound;
        var key = at.Folder.Keys[at.Slot]!;
        var action = this.catalog.Action(key.ActionId);
        if (action == null || !this.IsHeld(key))
            return await this.PressAsync(id, deviceId);
        if (this.WhyNot(action, key) is { } reason)
            return new PressResult(PressStatus.Disabled, reason);

        // A press made for another action or key (the deck changed under the phone) goes, its hold called off.
        if (this.held.TryGetValue((holder, id), out var before) && (before.Action != action || before.Key != key))
        {
            this.held.Remove((holder, id));
            await before.CallOffAsync();
        }
        if (!this.held.TryGetValue((holder, id), out var press))
        {
            press = new DeckPress(action, key, logger: this.logger);
            this.held[(holder, id)] = press;
        }
        Pressed(key.ActionId, deviceId);
        this.pressing.Add(id);
        this.KeyChanged?.Invoke(this, id);
        await press.DownAsync();
        return PressResult.Ok;
    }

    /// <summary>A phone's held key was let go, or <paramref name="lost"/> (the phone stopped saying so, or went): its hold called off.</summary>
    async Task LetGoAsync(string id, string holder, bool lost)
    {
        if (!this.held.TryGetValue((holder, id), out var press))
            return;
        try
        {
            if (lost)
                await press.CallOffAsync();
            else
                await press.UpAsync();
        }
        finally
        {
            if (!press.IsHolding)
                this.held.Remove((holder, id));
            this.pressing.Remove(id);
            this.Refresh();
            this.KeyChanged?.Invoke(this, id);
        }
    }

    /// <summary>
    /// Runs an action that's on no key, as a key with these parameters would: the Assistant's <c>run_action</c>. Said for
    /// usage as a key's press is, from <paramref name="from"/>, and refused for the same reasons (scripts off, not
    /// available), so asking for something does what pressing it would and no more. On the main thread.
    /// </summary>
    public async Task<PressResult> RunActionAsync(DeckAction action, IReadOnlyDictionary<string, string> parameters, string from)
    {
        Usage.Action($"deck/{action.Id}", ("from", from));
        var key = new DeckKey { Id = $"{from}.{action.Id}", ActionId = action.Id, Parameters = parameters };
        return await this.RunAsync(key.Id, key, action);
    }

    /// <summary>
    /// Says a Deck key was pressed, for usage: by its action's id, never the key's (a key is the person's own, an action
    /// is Notcho's), and whether on the notch or a device.
    /// </summary>
    static void Pressed(string actionId, string? deviceId)
        => Usage.Action($"deck/{actionId}", ("from", deviceId == null ? "notch" : "device"));

    async Task<PressResult> RunAsync(string id, DeckKey? key, DeckAction? action, Func<Task>? own = null)
    {
        if (own == null && this.WhyNot(action, key) is { } reason)
            return new PressResult(PressStatus.Disabled, reason);
        if (!this.pressing.Add(id))
            return PressResult.Ok;

        this.KeyChanged?.Invoke(this, id);
        try
        {
            if (own != null)
                await own();
            else
                await action!.Run(key!, CancellationToken.None);
            return PressResult.Ok;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Deck key {Action} failed", action?.Id ?? id);
            return new PressResult(PressStatus.Failed, ex.Message);
        }
        finally
        {
            this.pressing.Remove(id);
            this.Refresh();
            this.KeyChanged?.Invoke(this, id);
        }
    }

    public Task<PressResult> SetDialAsync(string dialId, double value, string deviceId, CancellationToken cancellationToken)
        => this.dispatcher.DispatchAsync(() => this.SetDialAsync(dialId, value, (string?)deviceId));

    /// <summary>Turns a dial, clamped to its range; <paramref name="deviceId"/> is null for the notch.</summary>
    public async Task<PressResult> SetDialAsync(string dialId, double value, string? deviceId = null)
    {
        if (this.Layout.FindDial(dialId) is not { } at)
            return PressResult.NotFound;
        var dial = at.Folder.Dials[at.Slot]!;
        if (this.catalog.Dial(dial.ActionId) is not { } action || !action.IsAvailable || action.Value() == null || !Double.IsFinite(value))
            return new PressResult(PressStatus.Disabled, this.l.DialCantTurn);

        var clamped = Math.Clamp(value, action.Minimum(), action.Maximum());
        try
        {
            await action.Set(clamped);
            return PressResult.Ok;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Deck dial {Dial} failed", dial.ActionId);
            return new PressResult(PressStatus.Failed, ex.Message);
        }
        finally
        {
            this.Refresh(source: deviceId);
        }
    }

    public Task<PressResult> TurnDialAsync(string dialId, int notches, string deviceId, CancellationToken cancellationToken)
        => this.dispatcher.DispatchAsync(() => this.TurnDialAsync(dialId, notches, (string?)deviceId));

    /// <summary>
    /// Turns a relative dial by some notches, positive clockwise: its action is turned by the notches times the dial's
    /// step. <paramref name="deviceId"/> is null for the notch.
    /// </summary>
    public async Task<PressResult> TurnDialAsync(string dialId, int notches, string? deviceId = null)
    {
        if (this.Layout.FindDial(dialId) is not { } at)
            return PressResult.NotFound;
        var dial = at.Folder.Dials[at.Slot]!;
        if (this.catalog.Dial(dial.ActionId) is not { Turn: { } turn } action || !action.IsAvailable)
            return new PressResult(PressStatus.Disabled, this.l.DialCantTurn);
        var steps = JogDials.Steps(notches, this.StepOf(dial));
        if (steps == 0)
            return PressResult.Ok;

        try
        {
            await turn(steps);
            return PressResult.Ok;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Deck dial {Dial} failed", dial.ActionId);
            return new PressResult(PressStatus.Failed, ex.Message);
        }
        finally
        {
            this.Refresh(source: deviceId);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Keeping everyone current
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Reads every key's and dial's state again, and tells the notch and the phones about what changed.
    /// Called whenever something an action depends on changes, and every second while something counts.
    /// </summary>
    public void Refresh(string? source = null) => this.Refresh(true, source);

    void Refresh(bool raise, string? source = null)
    {
        var changed = false;
        foreach (var key in this.Layout.AllKeys)
        {
            var status = this.StatusOf(key);
            changed |= this.Track(new StateEvent(key.Id, status.IsActive, status.Enabled, status.LabelOverride, status.Value), raise);
        }

        foreach (var dial in this.Layout.AllDials)
        {
            var value = this.DialStateOf(dial, source);
            var active = this.catalog.Dial(dial.ActionId)?.IsActive() == true;
            changed |= this.Track(new StateEvent(dial.Id, active, value.Enabled, null), raise);
            changed |= this.Track(value, raise);
        }

        if (changed && raise)
            this.view = this.BuildView();
    }

    /// <summary>Notes a key's state; true, and the notch and phones told, when it's new.</summary>
    bool Track(StateEvent state, bool raise)
    {
        var known = this.states.TryGetValue(state.Id, out var last) && last == state;
        if (known)
            return false;
        this.states[state.Id] = state;
        if (raise)
        {
            this.KeyChanged?.Invoke(this, state.Id);
            this.Changed?.Invoke(this, new DeckHostEvent(State: state));
        }
        return true;
    }

    /// <summary>Notes a dial's value; true, and the notch and phones told, when it's new. Who turned it doesn't make it new.</summary>
    bool Track(DialEvent value, bool raise)
    {
        var known = this.dialValues.TryGetValue(value.Id, out var last) && last with { Source = null } == value with { Source = null };
        if (known)
            return false;
        this.dialValues[value.Id] = value;
        if (raise)
        {
            this.DialChanged?.Invoke(this, value);
            this.Changed?.Invoke(this, new DeckHostEvent(Dial: value));
        }
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // The phones' view
    // ---------------------------------------------------------------------------------------------

    public DeckView Snapshot() => this.view;

    DeckView BuildView()
    {
        var images = new Dictionary<string, string>();
        var (columns, rows) = DeckGrid.Dimensions(this.Layout.GridSize);

        ResolvedFace Wire(ResolvedFace face, string id, string state)
        {
            if (face.Image == null)
                return face;
            var imageId = $"{id}.{state}";
            images[imageId] = face.Image;
            return face with { Image = imageId };
        }

        KeyView Key(DeckKey key, KeyKind kind)
        {
            var status = this.StatusOf(key);
            var stateful = this.LookOf(key).Stateful;
            var name = key.Label ?? this.catalog.Action(key.ActionId)?.Name ?? (kind == KeyKind.Back ? this.l.Back : this.l.Folder);
            return new KeyView(
                key.Id,
                kind,
                key.FolderId,
                Wire(this.FaceOf(key, KeyState.Inactive, false), key.Id, "i"),
                stateful ? Wire(this.FaceOf(key, KeyState.Active, true), key.Id, "a") : null,
                Wire(this.FaceOf(key, KeyState.Pressed, false), key.Id, "p"),
                stateful ? Wire(this.FaceOf(key, KeyState.Pressed, true), key.Id, "ap") : null,
                status.IsActive,
                status.Enabled,
                key.Confirm,
                status.LabelOverride,
                name,
                status.Value,
                this.IsHeld(key));
        }

        DialView Dial(DeckDial dial)
        {
            var value = this.DialStateOf(dial);
            var action = this.catalog.Dial(dial.ActionId);
            var stateful = this.LookOf(dial).Stateful;
            var active = action?.IsActive() == true;
            return new DialView(
                dial.Id,
                Wire(this.FaceOf(dial, KeyState.Inactive, false), dial.Id, "i"),
                stateful ? Wire(this.FaceOf(dial, KeyState.Active, true), dial.Id, "a") : null,
                Wire(this.FaceOf(dial, KeyState.Pressed, false), dial.Id, "p"),
                stateful ? Wire(this.FaceOf(dial, KeyState.Pressed, true), dial.Id, "ap") : null,
                active,
                value.Enabled,
                this.HasPress(dial),
                value.Minimum,
                value.Maximum,
                this.StepOf(dial),
                value.Value,
                value.Display,
                dial.TrackColor ?? DeckStyle.DefaultTrackColor,
                dial.Label ?? action?.Name ?? this.l.Dial,
                action?.IsRelative == true);
        }

        var folders = this.Layout.Folders.Select(folder =>
        {
            var keys = folder.Keys.Select((key, slot) =>
            {
                if (slot == 0 && !folder.IsRoot)
                    return Key(new DeckKey { Id = $"back.{folder.Id}", ActionId = DeckActionIds.Back, Label = this.l.Back }, KeyKind.Back);
                if (key == null)
                    return null;
                return Key(key, key.ActionId == DeckActionIds.Folder ? KeyKind.Folder : KeyKind.Action);
            }).ToList();
            var dials = folder.Dials.Select(d => d == null ? null : Dial(d)).ToList();
            return new FolderView(folder.Id, folder.Name, folder.ParentId, keys, dials);
        }).ToList();

        this.images = images;
        // Pictures no key shows any more aren't kept.
        lock (this.imageCache)
        {
            var used = images.Values.ToHashSet();
            foreach (var gone in this.imageCache.Keys.Where(path => !used.Contains(path)).ToList())
                this.imageCache.Remove(gone);
        }
        return new DeckView(columns, rows, this.Layout.DialCount, this.Layout.Root.Id, folders, this.ComputerName, this.revision);
    }

    /// <summary>A key image for a phone: the picture itself, or the file manager's icon for an app or file.</summary>
    public DeckFile? Image(string imageId)
    {
        if (!this.images.TryGetValue(imageId, out var path))
            return null;

        DeckFile? image = null;
        try
        {
            // Kept with when the file last changed, so a picture replaced under the same name is read again (and replaces
            // the old copy rather than adding one).
            var written = File.GetLastWriteTimeUtc(path).Ticks;
            lock (this.imageCache)
            {
                if (this.imageCache.TryGetValue(path, out var cached) && cached.Written == written)
                    return cached.Image;
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            var file = new FileInfo(path);
            if (ImageExtensions.Contains(extension) && file.Exists && file.Length <= MaxImageBytes)
            {
                var type = extension switch { ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", _ => "image/jpeg" };
                image = new DeckFile(type, File.ReadAllBytes(path));
            }
            else
            {
                // The platform reads icons through its UI toolkit, which wants the main thread. Called from the
                // server's thread, so waiting here never holds the main thread up.
                var icon = this.dispatcher.DispatchAsync(() => Ui.Platform.FileIcon(path, 256));
                var png = icon.Wait(TimeSpan.FromSeconds(5)) ? icon.Result : null;
                if (png != null)
                    image = new DeckFile("image/png", png);
            }

            // Nothing is kept for one that couldn't be had (an icon that took too long, say): the next ask tries again.
            if (image != null)
            {
                lock (this.imageCache)
                    this.imageCache[path] = (written, image);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or AggregateException)
        {
            this.logger.LogWarning(ex, "Couldn't read the key image {Path}", path);
        }
        return image;
    }
}

/// <summary>The deck's Get started steps, by id (stored once done: never renamed).</summary>
public static class DeckGuide
{
    /// <summary>A phone is paired (a setup step, checked).</summary>
    public const string Paired = "deck.pair";

    /// <summary>A key was pressed on a phone.</summary>
    public const string PressedOnPhone = "deck.press";
}
