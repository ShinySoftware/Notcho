using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// The computer's sound devices on the phone: the Sound page, with the default output and input to pick, a level for every
/// device, and the two quick mutes, for the sound and for the microphone. Only where the head can list its devices
/// (<see cref="Platform.ISoundDevices"/>); elsewhere the page isn't offered.
/// </summary>
public sealed class SoundChip : NotchoChip
{
    public override string Id => "sound";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Services.AddSingleton<DeckSound>();
        chip.DeckPage<SoundModule>();
    }
}
