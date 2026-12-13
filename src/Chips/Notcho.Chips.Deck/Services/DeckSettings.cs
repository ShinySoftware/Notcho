using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Deck's settings, under the names they always had.</summary>
public sealed class DeckSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(DeckDevices), nameof(DeckScriptsEnabled), nameof(DeckInputEnabled), nameof(DeckInputDevices), nameof(DeckPhoneGrants), nameof(PresentRestoreInput), nameof(PresentPhoneInput), nameof(DeckPresentProfilesLocal), nameof(DeckGamepadsEnabled)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Backed up but never synced: this computer's port, its own certificate the phones were told to trust, and whether Remote starts with it.</summary>
    static readonly HashSet<string> NotSynced = [nameof(DeckPort), nameof(DeckUseHttps), nameof(DeckRemoteAtLaunch)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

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
    /// The deck as it was before the last reset to the starting deck, as JSON, for Undo the reset; null when there's
    /// nothing to undo. Cleared once the deck is changed again.
    /// </summary>
    public string? DeckLayoutBeforeReset
    {
        get => this.Text(nameof(this.DeckLayoutBeforeReset));
        set => this.Set(nameof(this.DeckLayoutBeforeReset), value);
    }

    /// <summary>
    /// The starting deck's version a changed deck was last topped up to (<c>DeckDefaults.Version</c>), so new starting
    /// keys reach it once and a key taken away afterwards stays away.
    /// </summary>
    public double DeckDefaultsVersion
    {
        get => this.Double(nameof(this.DeckDefaultsVersion), 0);
        set => this.Set(nameof(this.DeckDefaultsVersion), value, notify: false);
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

    /// <summary>
    /// While Remote is on, this computer's deck is announced on the network and other Notchos' are listed on phones, so
    /// one phone moves between computers. On unless turned off.
    /// </summary>
    public bool DeckNearby
    {
        get => this.Bool(nameof(this.DeckNearby), true);
        set => this.Set(nameof(this.DeckNearby), value);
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

    /// <summary>
    /// Paired phones may be game controllers (the phone app's Gamepad page): off until it's turned on, and never restored
    /// from a backup, like mouse and keyboard.
    /// </summary>
    public bool DeckGamepadsEnabled
    {
        get => this.Bool(nameof(this.DeckGamepadsEnabled), false);
        set => this.Set(nameof(this.DeckGamepadsEnabled), value);
    }

    /// <summary>What each button presses for player 1, where a controller becomes key presses (a Mac): "a=X, b=Z, start=Enter".</summary>
    public string DeckGamepadKeys1
    {
        get => this.Text(nameof(this.DeckGamepadKeys1)) ?? Notcho.Deck.GamepadKeyMap.DefaultFor(1);
        set => this.Set(nameof(this.DeckGamepadKeys1), value);
    }

    public string DeckGamepadKeys2
    {
        get => this.Text(nameof(this.DeckGamepadKeys2)) ?? Notcho.Deck.GamepadKeyMap.DefaultFor(2);
        set => this.Set(nameof(this.DeckGamepadKeys2), value);
    }

    public string DeckGamepadKeys3
    {
        get => this.Text(nameof(this.DeckGamepadKeys3)) ?? Notcho.Deck.GamepadKeyMap.DefaultFor(3);
        set => this.Set(nameof(this.DeckGamepadKeys3), value);
    }

    public string DeckGamepadKeys4
    {
        get => this.Text(nameof(this.DeckGamepadKeys4)) ?? Notcho.Deck.GamepadKeyMap.DefaultFor(4);
        set => this.Set(nameof(this.DeckGamepadKeys4), value);
    }

    /// <summary>A player's key map, 1 to 4.</summary>
    public string GamepadKeys(int player) => player switch
    {
        1 => this.DeckGamepadKeys1,
        2 => this.DeckGamepadKeys2,
        3 => this.DeckGamepadKeys3,
        _ => this.DeckGamepadKeys4
    };

    public void SetGamepadKeys(int player, string keys)
    {
        switch (player)
        {
            case 1:
                this.DeckGamepadKeys1 = keys;
                break;
            case 2:
                this.DeckGamepadKeys2 = keys;
                break;
            case 3:
                this.DeckGamepadKeys3 = keys;
                break;
            default:
                this.DeckGamepadKeys4 = keys;
                break;
        }
    }

    /// <summary>
    /// The phone pages hidden from phones (Settings ▸ Deck ▸ Phone pages), by module id (<c>remote</c>, <c>gamepad</c>), like
    /// the notch's hidden tabs. A page that's only switched off isn't here: it stays on the phone and says why.
    /// </summary>
    public string[] HiddenPhonePages
    {
        get => this.List(nameof(this.HiddenPhonePages)) ?? [];
        set => this.Set(nameof(this.HiddenPhonePages), value);
    }

    /// <summary>The paired phones given mouse and keyboard, by device id.</summary>
    public string[] DeckInputDevices
    {
        get => this.List(nameof(this.DeckInputDevices)) ?? [];
        set => this.Set(nameof(this.DeckInputDevices), value);
    }

    /// <summary>
    /// What each paired phone was allowed or refused (Settings ▸ Paired Devices), as "phone|grant|1" or "|0" lines; a grant not set for a
    /// phone follows the grant's own start (see <c>PhoneGrants</c>). Unset, it's what <see cref="DeckInputDevices"/> said, which
    /// it took over from: each phone given mouse and keyboard keeps it. Never backed up, as the phones aren't.
    /// </summary>
    public string[] DeckPhoneGrants
    {
        get => this.List(nameof(this.DeckPhoneGrants)) ?? [.. this.DeckInputDevices.Select(id => $"{id}|input|1")];
        set => this.Set(nameof(this.DeckPhoneGrants), value);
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

    /// <summary>
    /// Remote and the slide keys for every presentation mode but the first, "mode|setting|value" (see
    /// <see cref="PresentationOptionStore"/>); the first mode's are <see cref="PresentRemote"/> and <see cref="PresentSlideKeys"/>.
    /// </summary>
    public string[] DeckPresentProfiles
    {
        get => this.List(nameof(this.DeckPresentProfiles)) ?? [];
        set => this.Set(nameof(this.DeckPresentProfiles), value);
    }

    /// <summary>
    /// Phones' mouse and keyboard for every presentation mode but the first: never backed up or synced, as
    /// <see cref="PresentPhoneInput"/> isn't.
    /// </summary>
    public string[] DeckPresentProfilesLocal
    {
        get => this.List(nameof(this.DeckPresentProfilesLocal)) ?? [];
        set => this.Set(nameof(this.DeckPresentProfilesLocal), value);
    }

    /// <summary>Presentation mode turned on phones' mouse and keyboard and hasn't turned it off again yet.</summary>
    public bool PresentRestoreInput
    {
        get => this.Bool(nameof(this.PresentRestoreInput), false);
        set => this.Set(nameof(this.PresentRestoreInput), value, notify: false);
    }
}
