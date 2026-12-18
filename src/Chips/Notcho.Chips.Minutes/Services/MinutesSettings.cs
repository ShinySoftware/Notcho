namespace Notcho.Services;

/// <summary>Meeting minutes' settings. Names are prefixed with the chip's and never renamed.</summary>
public sealed class MinutesSettings : ChipSettings
{
    /// <summary>The shortcuts Settings offers for starting and stopping a recording; none to start with.</summary>
    public static readonly IReadOnlyList<string> KeyChoices = ["Control+Option+Command+M", "Control+Option+Command+R"];

    /// <summary>Backed up but never synced: the microphone is one plugged into this computer.</summary>
    static readonly HashSet<string> ThisComputer = [nameof(MinutesMicrophone)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>What the computer plays (the other side of a call) is recorded with the microphone.</summary>
    public bool MinutesComputerSound
    {
        get => this.Bool(nameof(this.MinutesComputerSound), true);
        set => this.Set(nameof(this.MinutesComputerSound), value);
    }

    /// <summary>The microphone picked, as <c>id|name</c>; empty for the system's default.</summary>
    public string MinutesMicrophone
    {
        get => this.Text(nameof(this.MinutesMicrophone)) ?? "";
        set => this.Set(nameof(this.MinutesMicrophone), value);
    }

    /// <summary>The action items go on the task list as soon as they're written.</summary>
    public bool MinutesAddTasks
    {
        get => this.Bool(nameof(this.MinutesAddTasks), true);
        set => this.Set(nameof(this.MinutesAddTasks), value);
    }

    /// <summary>The recording is kept once transcribed; otherwise only the text is (the default).</summary>
    public bool MinutesKeepRecording
    {
        get => this.Bool(nameof(this.MinutesKeepRecording), false);
        set => this.Set(nameof(this.MinutesKeepRecording), value);
    }

    /// <summary>The shortcut that starts and stops a recording (<see cref="KeyShortcuts"/>), or empty for none.</summary>
    public string MinutesKey
    {
        get => this.Text(nameof(this.MinutesKey)) ?? "";
        set => this.Set(nameof(this.MinutesKey), value);
    }

    /// <summary>The microphone's id from <see cref="MinutesMicrophone"/>; null for the system's default.</summary>
    public string? MicrophoneId => Split(this.MinutesMicrophone).Id;

    /// <summary>The microphone's name as it was when picked; null for the system's default.</summary>
    public string? MicrophoneName => Split(this.MinutesMicrophone).Name;

    /// <summary>A line <c>id|name</c> taken apart, at the last separator so an id with one in it reads back whole.</summary>
    public static (string? Id, string? Name) Split(string line)
    {
        if (String.IsNullOrWhiteSpace(line))
            return (null, null);
        var at = line.LastIndexOf('|');
        return at <= 0 ? (line, line) : (line[..at], line[(at + 1)..]);
    }
}
