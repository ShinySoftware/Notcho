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

/// <summary>
/// An action's state now: on or off, a live label (a timer's time left), and a live value drawn large in place of the
/// key's icon (a temperature, a city's time, how busy the CPU is). Read every second while the deck is on screen or Remote
/// is on, so it must be cheap.
/// </summary>
public sealed record DeckActionState(bool IsActive, string? Label = null, string? Value = null)
{
    public static readonly DeckActionState Off = new(false);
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

    public required Func<DeckKey, CancellationToken, Task> Run { get; init; }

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

    public double Number(DeckKey key, string name)
    {
        var p = this.Parameters.First(x => x.Name == name);
        var text = key.Parameter(name) ?? p.Default;
        var value = Double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        return p.Maximum > p.Minimum ? Math.Clamp(value, p.Minimum, p.Maximum) : value;
    }
}

/// <summary>Something a dial controls: a value in a range, and something a press does.</summary>
public sealed class DeckDialAction
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required ActionLook Look { get; init; }

    public Func<bool> Available { get; init; } = () => true;

    public required Func<double> Minimum { get; init; }

    public required Func<double> Maximum { get; init; }

    public double DefaultStep { get; init; } = 1;

    /// <summary>The value now; null when it can't be read (nothing playing, no volume control).</summary>
    public required Func<double?> Value { get; init; }

    public required Func<double, string> Format { get; init; }

    public required Func<double, Task> Set { get; init; }

    public Func<bool> IsActive { get; init; } = () => false;

    /// <summary>The key action a press runs, unless the dial says otherwise; null when the dial presses itself.</summary>
    public string? DefaultPressActionId { get; init; }

    /// <summary>A press that belongs to the dial (starting the timer it set); used when <see cref="DefaultPressActionId"/> is null.</summary>
    public Func<Task>? Press { get; init; }

    public bool IsAvailable => this.Available();
}
