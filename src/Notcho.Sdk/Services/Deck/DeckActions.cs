using Notcho.Deck;

namespace Notcho.Services.Deck;

public enum DeckParameterKind
{
    Number,
    Text,
    Url,
    /// <summary>A file or app, picked with the file dialog.</summary>
    File,
    /// <summary>A script file, picked with the file dialog.</summary>
    Script,
    /// <summary>Arguments for a script, separated by spaces (quotes keep spaces in one).</summary>
    Arguments,
    /// <summary>One of the notch's tabs, by name.</summary>
    Tab,
    /// <summary>An audio file to play, picked with the file dialog.</summary>
    Sound,
    /// <summary>One of a list the action gives (see <see cref="DeckParameter.Choices"/>): a light, a city, a scene.</summary>
    Choice,
    /// <summary>
    /// Any colour, stored as #RRGGBB: picked from the action's swatches (<see cref="DeckParameter.Choices"/>, each a colour
    /// and its name) or typed as a hex code.
    /// </summary>
    Colour
}

/// <summary>One of a <see cref="DeckParameterKind.Choice"/> parameter's options: what's stored, and what the editor shows.</summary>
public sealed record DeckChoice(string Value, string Title);

/// <summary>A setting an action takes, stored by <see cref="Name"/> in the key's parameters.</summary>
public sealed record DeckParameter(string Name, string Title, DeckParameterKind Kind, string Default = "", string? Unit = null, double Minimum = 0, double Maximum = 0)
{
    /// <summary>
    /// For <see cref="DeckParameterKind.Choice"/>: the options, asked for each time the editor draws, so a list that
    /// changes (lights found, cities added) is always current. A stored value that's no longer offered is kept. For
    /// <see cref="DeckParameterKind.Colour"/> and <see cref="DeckParameterKind.Number"/>, quick picks beside the box where any
    /// value can be typed (a colour's swatches, a white's named warmths).
    /// </summary>
    public Func<IReadOnlyList<DeckChoice>> Choices { get; init; } = () => [];
}

/// <summary>A quick button's SF Symbol and tint (<see cref="DeckAction.Button"/>).</summary>
public sealed record ActionButton(string Symbol, Color Tint);

/// <summary>
/// An action's state now: on or off, a live label (a timer's time left), and a live value drawn large in place of the
/// key's icon (a temperature, a city's time, how busy the CPU is). Read every second while the deck is on screen or Remote
/// is on, so it must be cheap.
/// </summary>
public sealed record DeckActionState(bool IsActive, string? Label = null, string? Value = null)
{
    public static readonly DeckActionState Off = new(false);

    /// <summary>
    /// What's going is left where it is for now (the magnifier pinned), so the next press of a
    /// <see cref="DeckPressStyle.HoldTapPins"/> key picks it up rather than taking it away.
    /// </summary>
    public bool IsPinned { get; init; }
}

/// <summary>Something a key can do.</summary>
public sealed class DeckAction
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Where the editor lists it.</summary>
    public required string Group { get; init; }

    public required ActionLook Look { get; init; }

    public IReadOnlyList<DeckParameter> Parameters { get; init; } = [];

    /// <summary>Runs scripts or Shortcuts: only while they're allowed in Settings.</summary>
    public bool NeedsScripts { get; init; }

    public Func<bool> Available { get; init; } = () => true;

    /// <summary>
    /// What a press does: a Deck key's, a tap of a key whose style takes taps, and what any trigger that can't be held
    /// (a phone's key, a search's Return) gives a held action. Every action has one, so every action can be tapped.
    /// </summary>
    public required Func<DeckKey, CancellationToken, Task> Run { get; init; }

    /// <summary>
    /// How a trigger's down and up are read for this key (<see cref="PressRules"/>): a tap for everything but a held
    /// action's. Asked at each press, as it may follow the key's parameters (a Draw tool's kind).
    /// </summary>
    public Func<DeckKey, DeckPressStyle> PressStyle { get; init; } = _ => DeckPressStyle.Tap;

    /// <summary>
    /// For <see cref="DeckPressStyle.HoldOrToggle"/> and <see cref="DeckPressStyle.HoldTapPins"/>: the key is pressed on
    /// and off rather than held (a pointer tool's <c>Toggles</c>). Asked at each press.
    /// </summary>
    public Func<DeckKey, bool> Toggles { get; init; } = _ => false;

    /// <summary>
    /// Makes it a held action: started on a trigger's way down, and disposed on its way up (or on the press that ends it,
    /// for one pressed on and off). The token is cancelled, before it's disposed, when the hold is called off instead of
    /// let go: Esc, another key pressed with it (a modifier used in a shortcut), the trigger lost (a phone's link), or a
    /// tap of a <see cref="DeckPressStyle.Hold"/> key, which then runs <see cref="Run"/>.
    /// </summary>
    public Func<DeckKey, CancellationToken, Task<IAsyncDisposable>>? Hold { get; init; }

    /// <summary>For <see cref="DeckPressStyle.HoldTapPins"/>: leaves what's going where it is (true), or has it follow again (false).</summary>
    public Func<DeckKey, bool, Task>? Pin { get; init; }

    /// <summary>
    /// What Esc does to it while it's going (Draw stops, and only a later press clears); null where Esc means nothing to
    /// it. Called once for the action, however many triggers press it, by whoever hears Esc.
    /// </summary>
    public Func<DeckKey, Task>? Escape { get; init; }

    /// <summary>A held action: a trigger's down and up both reach it (<see cref="Hold"/>).</summary>
    public bool IsHeld => this.Hold != null;

    /// <summary>
    /// Whether a trigger bound to this key is watched now, beyond the action being available: a Draw tool that's off keeps
    /// its key, unwatched, so the key types as it always did.
    /// </summary>
    public Func<DeckKey, bool> Pressable { get; init; } = _ => true;

    /// <summary>
    /// Its keys are caught by its own feature rather than watched by <c>Presses</c>, which reads them from
    /// <see cref="IPressBindings"/>: the KVM's, which must work while it drives another computer.
    /// </summary>
    public bool CatchesOwnKeys { get; init; }

    /// <summary>
    /// How its quick button looks where Notcho draws its own buttons (the bar under every tab, the closed notch): an SF Symbol
    /// and a tint, which can follow the key (a Draw tool's own colour). Null takes the Deck's icon (<see cref="Look"/>) in its
    /// accent.
    /// </summary>
    public Func<DeckKey, ActionButton?> Button { get; init; } = _ => null;

    /// <summary>
    /// A press of its quick button in the open panel folds the panel away first when it starts something (not when it's lit
    /// and the press stops it): it wants the screen clear, or the app in front to have the keyboard.
    /// </summary>
    public bool FoldsPanel { get; init; }

    /// <summary>
    /// The key's state now. Read for every action, stateful or not: <see cref="DeckActionState.IsActive"/> counts only for
    /// a stateful look, but the label and value show on any key.
    /// </summary>
    public Func<DeckKey, DeckActionState> State { get; init; } = _ => DeckActionState.Off;

    /// <summary>A picture for the key when it has none of its own (an app's icon); a file path.</summary>
    public Func<DeckKey, string?> Image { get; init; } = _ => null;

    /// <summary>A label for a new key.</summary>
    public Func<DeckKey, string> Describe { get; init; } = _ => "";

    public bool IsAvailable => this.Available();

    /// <summary>
    /// Whether it needs what only a key's editor can give: a script, or an address, a file or some text it has no default
    /// for. The notch's search and the Assistant can fill in a number, a choice or a colour that was asked for in words,
    /// and nothing else, so they leave an action like this to a key.
    /// </summary>
    public bool NeedsPicking => this.NeedsScripts || this.Parameters.Any(p => !CanBeSaid(p.Kind) && String.IsNullOrEmpty(p.Default));

    /// <summary>Whether a parameter of this kind can be given in words (a number, one of its choices, a colour), rather than picked in the key's editor.</summary>
    public static bool CanBeSaid(DeckParameterKind kind) => kind is DeckParameterKind.Number or DeckParameterKind.Choice or DeckParameterKind.Colour;

    public double Number(DeckKey key, string name)
    {
        var p = this.Parameters.First(x => x.Name == name);
        var text = key.Parameter(name) ?? p.Default;
        var value = Double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        return p.Maximum > p.Minimum ? Math.Clamp(value, p.Minimum, p.Maximum) : value;
    }
}

/// <summary>
/// Something a dial controls: a value in a range (an absolute dial, drawn as a slider), or an endless wheel that steps
/// something each notch it's turned (a relative dial, set by <see cref="Turn"/>), and something a press does.
/// </summary>
public sealed class DeckDialAction
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required ActionLook Look { get; init; }

    public Func<bool> Available { get; init; } = () => true;

    /// <summary>The lowest value of an absolute dial; a relative dial has no range.</summary>
    public Func<double> Minimum { get; init; } = () => 0;

    /// <summary>The highest value of an absolute dial; a relative dial has no range.</summary>
    public Func<double> Maximum { get; init; } = () => 1;

    /// <summary>
    /// How far one step moves an absolute dial, unless the dial says otherwise; for a relative dial, how many steps each
    /// notch of the wheel takes (frames, lines, slides).
    /// </summary>
    public double DefaultStep { get; init; } = 1;

    /// <summary>The value now; null when it can't be read (nothing playing, no volume control), and always for a relative dial.</summary>
    public Func<double?> Value { get; init; } = () => null;

    /// <summary>An absolute dial's value as text ("62%").</summary>
    public Func<double, string> Format { get; init; } = _ => "";

    /// <summary>Sets an absolute dial's value, already clamped to its range.</summary>
    public Func<double, Task> Set { get; init; } = _ => Task.CompletedTask;

    /// <summary>
    /// Makes the dial relative, an endless wheel: called with the steps it was turned since last time (the notches times
    /// the dial's step), positive clockwise (forward: the next frame, further down, faster), negative the other way. A
    /// fast spin arrives as one call of several steps. Null for an absolute dial.
    /// </summary>
    public Func<int, Task>? Turn { get; init; }

    /// <summary>What a relative dial shows beside its name now (the shuttle's speed, "4 / 12"); empty for nothing.</summary>
    public Func<string> Reading { get; init; } = () => "";

    /// <summary>Whether it's an endless wheel (<see cref="Turn"/>) rather than a value in a range.</summary>
    public bool IsRelative => this.Turn != null;

    public Func<bool> IsActive { get; init; } = () => false;

    /// <summary>The key action a press runs, unless the dial says otherwise; null when the dial presses itself.</summary>
    public string? DefaultPressActionId { get; init; }

    /// <summary>A press that belongs to the dial (starting the timer it set); used when <see cref="DefaultPressActionId"/> is null.</summary>
    public Func<Task>? Press { get; init; }

    public bool IsAvailable => this.Available();
}
