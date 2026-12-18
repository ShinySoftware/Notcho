using Notcho.Deck;

namespace Notcho.Services;

/// <summary>
/// A paired phone being the computer's microphone from the Deck's Microphone page, for Dictation or the Assistant's voice.
/// Off for a new phone, since what it hears is typed on the computer or sent to the Assistant; given phone by phone in
/// Settings ▸ Paired Devices.
/// </summary>
sealed class MicrophoneGrant(MicrophoneModule module, MicrophoneGrantLocalized l) : IWebGrant
{
    /// <summary>Stored with each phone's grants: never renamed. The module's id too.</summary>
    public const string GrantId = MicrophoneRoutes.Module;

    public string Id => GrantId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "mic";
    public bool AllowedAtFirst => false;
    public bool IsAvailable => module.IsShown;
}
