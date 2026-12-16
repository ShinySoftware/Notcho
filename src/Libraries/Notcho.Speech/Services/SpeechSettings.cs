using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Speech to text's settings, under the names they always had.</summary>
public sealed class SpeechSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(VoiceNoteInput)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>
    /// Backed up but never synced: the engine and models this computer has, as each needs its own download, and the
    /// microphones and speakers picked, which are this computer's devices.
    /// </summary>
    static readonly HashSet<string> NotSynced = [nameof(SpeechEngine), nameof(ParakeetModel), nameof(WhisperModel), nameof(SpeechInputs), nameof(SpeechOutputs)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The microphone voice notes record from, by its device id; null is the system default.</summary>
    public string? VoiceNoteInput
    {
        get => this.Text(nameof(this.VoiceNoteInput)) is { Length: > 0 } id ? id : null;
        set => this.Set(nameof(this.VoiceNoteInput), value ?? "", notify: false);
    }

    /// <summary>
    /// The microphones listened to (Dictation, the Assistant's voice and everything else that turns speech into text), in
    /// order of preference, a line each (<c>id|name</c>, see <see cref="AudioDeviceChoice"/>): the first one connected is
    /// used, the system's default when none is. Empty, it's always the system's default.
    /// </summary>
    public string[] SpeechInputs
    {
        get => this.List(nameof(this.SpeechInputs)) ?? [];
        set => this.Set(nameof(this.SpeechInputs), value);
    }

    /// <summary>
    /// The speakers Notcho speaks through (the Assistant's spoken replies, Translation reading aloud, the World Clock's
    /// announcements), in order of preference, a line each (<c>id|name</c>, see <see cref="AudioDeviceChoice"/>): the
    /// first one connected is used, the system's default when none is. Empty, it's always the system's default.
    /// </summary>
    public string[] SpeechOutputs
    {
        get => this.List(nameof(this.SpeechOutputs)) ?? [];
        set => this.Set(nameof(this.SpeechOutputs), value);
    }

    /// <summary>Voice notes are turned into text once they're recorded, where the computer can do it.</summary>
    public bool VoiceNotesTranscribe
    {
        get => this.Bool(nameof(this.VoiceNotesTranscribe), true);
        set => this.Set(nameof(this.VoiceNotesTranscribe), value);
    }

    /// <summary>
    /// The Parakeet model in use, by <c>ParakeetModel</c> name; empty for the one recommended for the computer's
    /// language (English only for English, else the 25-language model).
    /// </summary>
    public string ParakeetModel
    {
        get => this.Text(nameof(this.ParakeetModel)) ?? "";
        set => this.Set(nameof(this.ParakeetModel), value);
    }

    /// <summary>
    /// What turns speech into text everywhere Notcho listens (voice notes, Translation's Speak, the Teleprompter):
    /// the computer's own recognizer, or Whisper on this computer. Linux has no recognizer of its own, so
    /// there it's always Whisper, whatever this says (see <see cref="SpeechToText.Engine"/>).
    /// </summary>
    public SpeechEngine SpeechEngine
    {
        get => Enum.TryParse<SpeechEngine>(this.Text(nameof(this.SpeechEngine)), out var engine) ? engine : SpeechEngine.Platform;
        set => this.Set(nameof(this.SpeechEngine), value.ToString());
    }

    /// <summary>The Whisper model to use, by its file name (ggml-base.en.bin); null for the recommended one.</summary>
    public string? WhisperModel
    {
        get => this.Text(nameof(this.WhisperModel)) is { Length: > 0 } name ? name : null;
        set => this.Set(nameof(this.WhisperModel), value ?? "");
    }

    /// <summary>Whisper models download only over Wi-Fi, waiting for it on any other connection. Off unless asked for.</summary>
    public bool WhisperWifiOnly
    {
        get => this.Bool(nameof(this.WhisperWifiOnly), false);
        set => this.Set(nameof(this.WhisperWifiOnly), value);
    }
}
