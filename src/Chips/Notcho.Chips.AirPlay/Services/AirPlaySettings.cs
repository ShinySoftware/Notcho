using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>AirPlay's settings, under the names they always had.</summary>
public sealed class AirPlaySettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(AirPlayPairedDevices)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Backed up but never synced: whether this computer is a receiver, and the name devices list it under.</summary>
    static readonly HashSet<string> NotSynced = [nameof(AirPlayEnabled), nameof(AirPlayName)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>Phones, tablets and Macs can mirror their screen to Notcho: it's advertised on the network while on.</summary>
    public bool AirPlayEnabled
    {
        get => this.Bool(nameof(this.AirPlayEnabled), false);
        set => this.Set(nameof(this.AirPlayEnabled), value);
    }

    /// <summary>The name devices list the receiver under. Not the computer's name, which macOS's own receiver already uses.</summary>
    public string AirPlayName
    {
        get => this.Text(nameof(this.AirPlayName)) is { Length: > 0 } name ? name : "Notcho";
        set => this.Set(nameof(this.AirPlayName), value.Trim());
    }

    /// <summary>The display offered to devices, which is what they encode at: "720", "1080", "1440" or "2160" (4K, H.265).</summary>
    public string AirPlayResolution
    {
        get => this.Text(nameof(this.AirPlayResolution)) is { } value && value is "720" or "1080" or "1440" or "2160" ? value : "1080";
        set => this.Set(nameof(this.AirPlayResolution), value);
    }

    /// <summary>A device has to type a code shown on this computer before it can mirror.</summary>
    public bool AirPlayRequireCode
    {
        get => this.Bool(nameof(this.AirPlayRequireCode), false);
        set => this.Set(nameof(this.AirPlayRequireCode), value);
    }

    /// <summary>New device windows float over every other window.</summary>
    public bool AirPlayKeepOnTop
    {
        get => this.Bool(nameof(this.AirPlayKeepOnTop), false);
        set => this.Set(nameof(this.AirPlayKeepOnTop), value, notify: false);
    }

    /// <summary>Recordings are the device's own stream (Original) or re-encoded onto a canvas (Canvas).</summary>
    public string AirPlayRecordingMode
    {
        get => this.Text(nameof(this.AirPlayRecordingMode)) is "Canvas" ? "Canvas" : "Original";
        set => this.Set(nameof(this.AirPlayRecordingMode), value);
    }

    /// <summary>The canvas recordings are letterboxed onto: "1920x1080", "1080x1920", "1280x720" or "1080x1080".</summary>
    public string AirPlayCanvas
    {
        get => this.Text(nameof(this.AirPlayCanvas)) is { } value && value is "1920x1080" or "1080x1920" or "1280x720" or "1080x1080" ? value : "1920x1080";
        set => this.Set(nameof(this.AirPlayCanvas), value);
    }

    /// <summary>The canvas's colour, "#RRGGBB".</summary>
    public string AirPlayBackground
    {
        get => this.Text(nameof(this.AirPlayBackground)) is { Length: 7 } value && value[0] == '#' ? value : "#000000";
        set => this.Set(nameof(this.AirPlayBackground), value);
    }

    /// <summary>The devices that have typed the connection code, by their public keys (hex): they aren't asked again.</summary>
    public IReadOnlyList<string> AirPlayPairedDevices
    {
        get => this.List(nameof(this.AirPlayPairedDevices)) ?? [];
        set => this.Set(nameof(this.AirPlayPairedDevices), value.ToArray(), notify: false);
    }
}
