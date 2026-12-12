using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Services;

// The sound module's seam: the devices as a phone sees them, kept behind an interface so the module can be tested with a
// fake.

/// <summary>
/// The computer's side of the sound hub: what a phone is told, and what it may ask. Everything here is read and run on the
/// hub's threads, never the main thread: listing the devices can take a moment (on Linux, it's <c>pactl</c>).
/// </summary>
interface IDeckSound
{
    /// <summary>The Sound page's name, for Settings ▸ Deck ▸ Phone pages.</summary>
    string PageName { get; }

    /// <summary>Whether this computer can list its devices at all: the page is offered only then.</summary>
    bool IsSupported { get; }

    /// <summary>What a phone shows, as it is now.</summary>
    SoundView Snapshot();

    /// <summary>A phone's command, already checked, naming a device the phone was shown.</summary>
    void Do(SoundCommand command);

    /// <summary>A device came or went, the default moved, or a level or mute changed. Any thread, often in bursts.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// The head's <see cref="ISoundDevices"/>, as the sound module sees it. A device with no mute of its own (the Mac's built-in
/// microphone) is muted by turning it down to nothing and back up to the level it had, which every app hears as silence all
/// the same, so the page's mute buttons work on every device that has a level.
/// </summary>
public sealed class DeckSound : IDeckSound
{
    /// <summary>Below this a level is nothing: what a device turned down to mute it reads.</summary>
    internal const float Silent = 0.001f;

    /// <summary>The level put back when the one before muting isn't known (Notcho quit while it was turned down).</summary>
    internal const float DefaultLevel = 0.75f;

    readonly ISoundDevices? devices;
    readonly DeckSoundLocalized l;
    readonly Lock gate = new();
    /// <summary>The levels devices without a mute had before they were turned down to mute them, to put back.</summary>
    readonly Dictionary<(AudioDirection, string), float> levelsBeforeMute = [];

    public DeckSound(IEnumerable<ISoundDevices> devices, DeckSoundLocalized l)
    {
        this.devices = devices.FirstOrDefault();
        this.l = l;
    }

    public string PageName => this.l.PageName;

    public bool IsSupported => this.devices?.IsSupported == true;

    public event EventHandler? Changed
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

    public SoundView Snapshot() => this.IsSupported ? View(this.devices!.Devices()) : SoundView.Unsupported;

    public void Do(SoundCommand command)
    {
        if (this.devices is not { IsSupported: true } devices)
            return;
        lock (this.gate)
            Run(devices, command, this.levelsBeforeMute);
    }

    /// <summary>The devices as a phone sees them: each direction by name, a device turned down to nothing without a mute of its own counted as muted.</summary>
    internal static SoundView View(IReadOnlyList<SoundDeviceInfo> devices)
    {
        SoundDevice[] Of(AudioDirection direction) => devices
            .Where(d => d.Direction == direction)
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .Select(d => new SoundDevice(d.Id, d.Name, d.IsDefault, d.Volume is { } v ? Math.Round(Math.Clamp(v, 0f, 1f), 3) : null, IsMuted(d), d.CanMute || d.Volume != null))
            .ToArray();
        return new SoundView(true, Of(AudioDirection.Output), Of(AudioDirection.Input));
    }

    /// <summary>Muted by its own mute, or (a device without one) turned down to nothing.</summary>
    internal static bool IsMuted(SoundDeviceInfo device) => device.CanMute ? device.IsMuted : device.Volume is < Silent;

    /// <summary>
    /// Runs one command against the devices: <paramref name="levels"/> holds what devices without a mute were at before
    /// they were turned down, between calls.
    /// </summary>
    internal static void Run(ISoundDevices devices, SoundCommand command, Dictionary<(AudioDirection, string), float> levels)
    {
        var direction = command.Direction == SoundDirection.Output ? AudioDirection.Output : AudioDirection.Input;
        switch (command.Action)
        {
            case SoundAction.SetDefault:
                devices.SetDefault(command.Device!, direction);
                break;
            case SoundAction.SetVolume:
                SetVolume(devices, Find(devices, direction, command.Device), (float)command.Volume, levels);
                break;
            case SoundAction.SetMuted:
                Mute(devices, Find(devices, direction, command.Device), command.Muted, levels);
                break;
            case SoundAction.MuteDefault:
                Mute(devices, devices.Devices().FirstOrDefault(d => d.Direction == direction && d.IsDefault), command.Muted, levels);
                break;
        }
    }

    static SoundDeviceInfo? Find(ISoundDevices devices, AudioDirection direction, string? id)
        => devices.Devices().FirstOrDefault(d => d.Direction == direction && d.Id == id);

    /// <summary>A level set by hand: a muted device comes back on above nothing, as the computer's own slider does.</summary>
    static void SetVolume(ISoundDevices devices, SoundDeviceInfo? device, float volume, Dictionary<(AudioDirection, string), float> levels)
    {
        if (device is not { Volume: not null })
            return;
        devices.SetVolume(device.Id, device.Direction, volume);
        // Chosen now: the level from before a mute isn't the one to go back to any more.
        levels.Remove((device.Direction, device.Id));
        if (volume >= Silent && device is { CanMute: true, IsMuted: true })
            devices.SetMuted(device.Id, device.Direction, false);
    }

    /// <summary>
    /// Mutes or unmutes a device: by its own mute where it has one, else by turning it down to nothing and back up to the
    /// level it had (or <see cref="DefaultLevel"/> when that isn't known).
    /// </summary>
    static void Mute(ISoundDevices devices, SoundDeviceInfo? device, bool muted, Dictionary<(AudioDirection, string), float> levels)
    {
        if (device == null)
            return;
        if (device.CanMute)
        {
            devices.SetMuted(device.Id, device.Direction, muted);
            return;
        }
        if (device.Volume is not { } level)
            return;

        var key = (device.Direction, device.Id);
        if (muted)
        {
            // Turned down already (muted twice): the level from before the first is the one to keep.
            if (level >= Silent)
                levels[key] = level;
            devices.SetVolume(device.Id, device.Direction, 0f);
        }
        else if (level < Silent)
        {
            devices.SetVolume(device.Id, device.Direction, levels.TryGetValue(key, out var before) && before >= Silent ? before : DefaultLevel);
            levels.Remove(key);
        }
    }
}
