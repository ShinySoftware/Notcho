using Shiny;
using Shiny.Audio;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// The speakers Notcho speaks through: picked in Settings in order of preference (<see cref="SpeechSettings.SpeechOutputs"/>),
/// handed to the head's voice with every utterance as <see cref="TextToSpeechOptions.OutputDevices"/>, and Shiny.Speech
/// speaks through the first of them connected, the system's default when none is. Everything that speaks (the
/// Assistant's replies, Translation reading aloud, the World Clock's announcements) passes its options through
/// <see cref="Apply"/>.
/// </summary>
/// <remarks>
/// Honoured by the computer's own voice on macOS (its engine's output) and Windows (its player's device), and by any
/// cloud voice through its player. Where the head can't list speakers, or has no voice, there's nothing to pick and
/// Settings doesn't offer it.
/// </remarks>
[Singleton]
public sealed class SpeechOutput
{
    readonly SpeechSettings settings;
    readonly IAudioDevices? devices;
    readonly bool hasVoice;

    public SpeechOutput(SpeechSettings settings, IEnumerable<IAudioDevices> devices, IEnumerable<ITextToSpeechService> voices)
    {
        this.settings = settings;
        this.devices = devices.FirstOrDefault();
        this.hasVoice = voices.Any();
    }

    /// <summary>The head can list the computer's speakers and has a voice to speak through them.</summary>
    public bool CanPick => this.devices != null && this.hasVoice;

    /// <summary>The speakers connected now, in the system's order; none where the head can't list them.</summary>
    public IReadOnlyList<AudioDevice> Outputs => this.devices?.GetOutputs() ?? [];

    /// <summary>The speakers picked in Settings, in order of preference.</summary>
    public IReadOnlyList<PickedDevice> PickedOutputs
    {
        get => AudioDeviceChoice.Read(this.settings.SpeechOutputs);
        set => this.settings.SpeechOutputs = AudioDeviceChoice.Write(value);
    }

    /// <summary>The picked speakers as Shiny.Speech takes them, in order, connected or not.</summary>
    public IReadOnlyList<AudioDevice> OutputDevices => AudioDeviceChoice.ToDevices(this.PickedOutputs, AudioDeviceIo.Output);

    /// <summary>The speaker speech would play through now, by the library's rule: for Settings to show. Null for the default.</summary>
    public AudioDevice? Output => this.devices == null ? null : AudioDeviceChoice.Pick(this.PickedOutputs, this.Outputs);

    /// <summary>
    /// An utterance's options with the picked speakers, unless the caller named its own. Read at each utterance, so a
    /// speaker plugged in or picked counts from the next thing said.
    /// </summary>
    public TextToSpeechOptions Apply(TextToSpeechOptions? options)
    {
        options ??= new TextToSpeechOptions();
        return options.OutputDevices is { Count: > 0 } ? options : options with { OutputDevices = this.OutputDevices };
    }

    /// <summary>A speaker came or went, or the default moved. Raised on any thread; only Settings listens, while it shows.</summary>
    public event EventHandler? OutputsChanged
    {
        add
        {
            if (this.devices != null)
                this.devices.Changed += value;
        }
        remove
        {
            if (this.devices != null)
                this.devices.Changed -= value;
        }
    }
}
