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
    Sound
}

/// <summary>A setting an action takes, stored by <see cref="Name"/> in the key's parameters.</summary>
public sealed record DeckParameter(string Name, string Title, DeckParameterKind Kind, string Default = "", string? Unit = null, double Minimum = 0, double Maximum = 0);

/// <summary>An action's state now: on or off, and a live label (a timer's time left).</summary>
public sealed record DeckActionState(bool IsActive, string? Label = null)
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
