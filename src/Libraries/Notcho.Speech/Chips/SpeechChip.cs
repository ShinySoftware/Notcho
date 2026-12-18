using Shiny.Speech.Parakeet;
using Shiny.Speech.Whisper;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Speech to text, for everything in Notcho that listens (voice notes, Dictation, the Assistant's voice, live captions,
/// Translation's Speak, the Teleprompter following your voice), all at once through one shared listening: the engine,
/// its models and their downloads, its page in Settings and the download's badge, and a paired phone as the microphone
/// (the Deck's Microphone page). No tab of its own. Chips that listen say <c>chip.Requires(SpeechChip.ChipId)</c>.
/// </summary>
/// <remarks>
/// The head registers the platform's own recognizer (where there is one), Shiny.Audio's services and Shiny.Net.Http's
/// transfers with <see cref="SpeechModelDownloads"/>, for Whisper's models.
/// </remarks>
public sealed class SpeechChip : NotchoChip
{
    public const string ChipId = "speech";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddSpeechServices();
        chip.Services.AddStronglyTypedLocalizations();
        // Whisper, for speech to text on every head without the OS recognizer (and the only one on Linux). Models are never
        // downloaded by themselves: SpeechModels downloads one when it's picked in Settings, through the head's transfers.
        chip.Services.AddWhisperTranscriber(new WhisperConfig { AutoDownloadModel = false });
        chip.Services.AddSingleton<WhisperSpeechToTextProvider>();
        // Parakeet (NVIDIA's, through sherpa-onnx): much faster than Whisper, for Dictation's push to talk and as a third
        // engine for everything else. Its models download from Settings too, never by themselves.
        chip.Services.AddParakeetTranscriber(new ParakeetConfig { AutoDownloadModel = false });
        chip.Services.AddSingleton<ParakeetSpeechToTextProvider>();

        chip.Settings<SpeechSettings>();
        chip.SettingsPage<SpeechPage>();
        // The same sections for a page that takes them in (Dictation's).
        chip.Services.AddTransient<SpeechSettingsSections>();
        chip.Item<ModelDownloadItem>();
        chip.Services.AddSingleton<SpeechNotes>();
        chip.Lifecycle<SpeechNotes>(StartPhase.Early);

        // A paired phone as the microphone (the Deck's Microphone page), for everything that listens. By its
        // class only: as an IAudioSource it would stand in for the head's microphone everywhere.
        chip.Services.AddSingleton<PhoneMicrophone>();
        chip.DeckPage<MicrophoneModule>();
        chip.WebGrant<MicrophoneGrant>();
    }
}

/// <summary>The notes that say Whisper needs a model open Settings where its models are (Dictation, or Speech to Text).</summary>
sealed class SpeechNotes(INotches notches, SpeechSettingsPlace place) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        SpeechNote.OpenSettings = () => notches.OpenSettings(place.PageId);
        return Task.CompletedTask;
    }
}
