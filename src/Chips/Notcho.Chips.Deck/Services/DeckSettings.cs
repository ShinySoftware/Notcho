using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Deck's settings, under the names they always had.</summary>
public sealed class DeckSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(DeckDevices), nameof(DeckScriptsEnabled), nameof(DeckInputEnabled), nameof(DeckInputDevices), nameof(PresentRestoreInput), nameof(PresentPhoneInput)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    // ---------------------------------------------------------------------------------------------
    // The deck
    // ---------------------------------------------------------------------------------------------

    /// <summary>The deck's keys, dials and folders, as JSON (see <c>DeckLayout</c>). Null until it's first changed.</summary>
    public string? DeckLayout
    {
        get => this.Text(nameof(this.DeckLayout));
        set => this.Set(nameof(this.DeckLayout), value);
    }

    /// <summary>
    /// Keys may run scripts and Shortcuts. Off unless turned on, and never restored from a backup: a backup
    /// opened on another computer shouldn't arm scripts there.
    /// </summary>
    public bool DeckScriptsEnabled
    {
        get => this.Bool(nameof(this.DeckScriptsEnabled), false);
        set => this.Set(nameof(this.DeckScriptsEnabled), value);
    }

    /// <summary>Turn Remote on when Notcho starts. Off unless asked for.</summary>
    public bool DeckRemoteAtLaunch
    {
        get => this.Bool(nameof(this.DeckRemoteAtLaunch), false);
        set => this.Set(nameof(this.DeckRemoteAtLaunch), value);
    }

    /// <summary>Minutes Remote stays on with no phone connected before it turns itself off; 0 never.</summary>
    public double DeckRemoteAutoOff
    {
        get => this.Double(nameof(this.DeckRemoteAutoOff), 60);
        set => this.Set(nameof(this.DeckRemoteAutoOff), Math.Max(0, Math.Round(value)));
    }

    /// <summary>The notch asks Allow / Deny for each new phone, as well as it giving the right code.</summary>
    public bool DeckAskBeforePairing
    {
        get => this.Bool(nameof(this.DeckAskBeforePairing), false);
        set => this.Set(nameof(this.DeckAskBeforePairing), value);
    }

    /// <summary>
    /// Remote serves over HTTPS, with a certificate of this computer's own. Off unless turned on: phones warn
    /// about the certificate until each one is told to trust it.
    /// </summary>
    public bool DeckUseHttps
    {
        get => this.Bool(nameof(this.DeckUseHttps), false);
        set => this.Set(nameof(this.DeckUseHttps), value);
    }

    public const int DefaultDeckPort = 47800;

    /// <summary>The port Remote listens on. A fixed one keeps a phone's bookmark working.</summary>
    public double DeckPort
    {
        get => this.Double(nameof(this.DeckPort), DefaultDeckPort);
        set => this.Set(nameof(this.DeckPort), Math.Clamp(Math.Round(value), 1024, 65535));
    }

    /// <summary>The paired phones (names and when), as JSON; their token hashes are in <see cref="Secrets"/>.</summary>
    public string? DeckDevices
    {
        get => this.Text(nameof(this.DeckDevices));
        set => this.Set(nameof(this.DeckDevices), value, notify: false);
    }

    /// <summary>
    /// Paired phones may move this computer's pointer and type. Off unless turned on, and never restored from
    /// a backup: a backup opened on another computer shouldn't let phones drive it.
    /// </summary>
    public bool DeckInputEnabled
    {
        get => this.Bool(nameof(this.DeckInputEnabled), false);
        set => this.Set(nameof(this.DeckInputEnabled), value);
    }

    /// <summary>The paired phones given mouse and keyboard, by device id.</summary>
    public string[] DeckInputDevices
    {
        get => this.List(nameof(this.DeckInputDevices)) ?? [];
        set => this.Set(nameof(this.DeckInputDevices), value);
    }

    /// <summary>Presentation mode turns on the deck's Remote, for phones, when it's off.</summary>
    public bool PresentRemote
    {
        get => this.Bool(nameof(this.PresentRemote), true);
        set => this.Set(nameof(this.PresentRemote), value);
    }

    /// <summary>Presentation mode makes sure the deck has its Presentation folder, and opens it in the notch.</summary>
    public bool PresentSlideKeys
    {
        get => this.Bool(nameof(this.PresentSlideKeys), true);
        set => this.Set(nameof(this.PresentSlideKeys), value);
    }

    /// <summary>
    /// Presentation mode lets paired phones use the mouse and keyboard (<see cref="DeckInputEnabled"/>) while it
    /// runs. Never restored from a backup, for the same reason as that switch.
    /// </summary>
    public bool PresentPhoneInput
    {
        get => this.Bool(nameof(this.PresentPhoneInput), false);
        set => this.Set(nameof(this.PresentPhoneInput), value);
    }

    /// <summary>Presentation mode turned on phones' mouse and keyboard and hasn't turned it off again yet.</summary>
    public bool PresentRestoreInput
    {
        get => this.Bool(nameof(this.PresentRestoreInput), false);
        set => this.Set(nameof(this.PresentRestoreInput), value, notify: false);
    }
}
