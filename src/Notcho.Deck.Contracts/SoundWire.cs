using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The sound module's hub: the phone app's Sound page showing the computer's sound devices, in and out, and setting them
// (the default for each direction, each device's level and mute). Every change on the computer, made from the phone or
// not, comes back as the whole view, so the phone only ever draws what the computer says.

/// <summary>
/// The computer's sound devices as a phone sees and sets them, at <c>/api/p/sound</c> (<see cref="SoundRoutes.Module"/>).
/// The phone joins once connected; from then it hears <see cref="Changed"/> with everything: on joining, and whenever a
/// device comes or goes, the default moves, or a level or mute changes.
/// </summary>
[UniversalHubContract]
public interface ISoundHub
{
    /// <summary>Start hearing the devices: how they are now comes at once, as <see cref="Changed"/>.</summary>
    Task Join();

    /// <summary>A command from the phone; one that doesn't check out (<see cref="SoundCommand.Checked"/>) is ignored.</summary>
    Task Do(SoundCommand command);

    /// <summary>
    /// A slider's level as it's dragged (<see cref="SoundAction.SetVolume"/>): sent without waiting for an answer, and only
    /// the newest of each slider, by <paramref name="slider"/>, so a slow line jumps to where the finger is rather than
    /// working through where it was.
    /// </summary>
    /// <param name="slider">Which slider: its direction and device, as the page names it.</param>
    [HubDelivery(HubDelivery.Latest, Key = 0)]
    void Slide(string slider, SoundCommand command);

    /// <summary>Everything a phone shows. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<SoundView> Changed;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(SoundView))]
[JsonSerializable(typeof(SoundCommand))]
public sealed partial class SoundJson : JsonSerializerContext;

/// <summary>Where the sound module lives.</summary>
public static class SoundRoutes
{
    /// <summary>The sound module's id (the Sound chip's), and its hub's name.</summary>
    public const string Module = "sound";
}

/// <summary>Which way sound goes through a device, on the wire.</summary>
public enum SoundDirection
{
    Output,
    Input
}

/// <summary>The commands, as the computer runs them.</summary>
public enum SoundAction
{
    /// <summary>Make <see cref="SoundCommand.Device"/> the default for its direction.</summary>
    SetDefault,

    /// <summary>Set <see cref="SoundCommand.Device"/>'s level to <see cref="SoundCommand.Volume"/>.</summary>
    SetVolume,

    /// <summary>Mute (or unmute, by <see cref="SoundCommand.Muted"/>) <see cref="SoundCommand.Device"/>.</summary>
    SetMuted,

    /// <summary>
    /// Mute (or unmute) whichever device is the default for <see cref="SoundCommand.Direction"/> when it arrives: the page's
    /// two big buttons, which mean "the microphone" and "the sound", not one device by name.
    /// </summary>
    MuteDefault
}

/// <summary>One command from a phone.</summary>
/// <param name="Device">The device's id, as <see cref="SoundDevice.Id"/> gave it; unused by <see cref="SoundAction.MuteDefault"/>.</param>
/// <param name="Volume">0..1, for <see cref="SoundAction.SetVolume"/>.</param>
/// <param name="Muted">On or off, for <see cref="SoundAction.SetMuted"/> and <see cref="SoundAction.MuteDefault"/>: what the
/// button should leave it at, not a toggle, so a press made on a view that's out of date still does what it showed.</param>
public readonly record struct SoundCommand(SoundAction Action, SoundDirection Direction, string? Device = null, double Volume = 0, bool Muted = false)
{
    /// <summary>The longest device id taken from a phone; the systems' own are far shorter.</summary>
    public const int MaxDeviceLength = 512;

    /// <summary>
    /// The command as the computer runs it: a level kept to 0..1, and only what the action uses carried; null for an action
    /// or direction it doesn't know, a device it needs and wasn't named, or a level that isn't a number. What comes off the
    /// wire is whatever the phone sent.
    /// </summary>
    public SoundCommand? Checked()
    {
        if (!Enum.IsDefined(this.Action) || !Enum.IsDefined(this.Direction))
            return null;
        if (this.Action == SoundAction.MuteDefault)
            return new SoundCommand(this.Action, this.Direction, Muted: this.Muted);
        if (String.IsNullOrEmpty(this.Device) || this.Device.Length > MaxDeviceLength)
            return null;
        return this.Action switch
        {
            SoundAction.SetVolume when Double.IsFinite(this.Volume) => new SoundCommand(this.Action, this.Direction, this.Device, Math.Clamp(this.Volume, 0, 1)),
            SoundAction.SetVolume => null,
            SoundAction.SetMuted => new SoundCommand(this.Action, this.Direction, this.Device, Muted: this.Muted),
            _ => new SoundCommand(this.Action, this.Direction, this.Device)
        };
    }
}

/// <summary>One sound device, as a phone sees it.</summary>
/// <param name="Id">The computer's id for it: sent back to name it in a command.</param>
/// <param name="Volume">0..1, or null when it has no level of its own (no slider).</param>
/// <param name="IsMuted">Muted, by its own mute or (a device without one) turned down to nothing.</param>
/// <param name="CanMute">It can be muted at all: by a mute of its own, or by its level. Without either, its mute button is off.</param>
public sealed record SoundDevice(string Id, string Name, bool IsDefault, double? Volume, bool IsMuted, bool CanMute);

/// <summary>Every sound device, as a phone sees it.</summary>
/// <param name="Supported">The computer can list its devices; without it the page says so, and the lists are empty.</param>
/// <param name="Outputs">Speakers and headphones, by name, so a row stays put when the default moves.</param>
/// <param name="Inputs">Microphones, by name.</param>
public sealed record SoundView(bool Supported, SoundDevice[] Outputs, SoundDevice[] Inputs)
{
    /// <summary>Nothing to show: the computer can't list its devices.</summary>
    public static readonly SoundView Unsupported = new(false, [], []);

    /// <summary>The default output, or null when there's none.</summary>
    [JsonIgnore]
    public SoundDevice? DefaultOutput => this.Outputs.FirstOrDefault(d => d.IsDefault);

    /// <summary>The default input, or null when there's none.</summary>
    [JsonIgnore]
    public SoundDevice? DefaultInput => this.Inputs.FirstOrDefault(d => d.IsDefault);

    /// <summary>The devices one way.</summary>
    public SoundDevice[] For(SoundDirection direction) => direction == SoundDirection.Output ? this.Outputs : this.Inputs;

    /// <summary>The same in everything a phone shows (the arrays compared by what's in them, which a record doesn't do).</summary>
    public bool SameAs(SoundView? other)
        => other != null
            && this.Supported == other.Supported
            && this.Outputs.SequenceEqual(other.Outputs)
            && this.Inputs.SequenceEqual(other.Inputs);
}
