using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck;
using Notcho.Deck.Server;
using Notcho.Platform;

namespace Notcho.Services.Deck;

/// <summary>
/// Mouse and keyboard from paired phones, and the deck's keystroke keys, over the head's
/// <see cref="IRemoteInput"/>. A phone may drive only while three things hold: the switch in Settings is on,
/// that phone has been given it, and the system lets Notcho control the computer.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class DeckInput : IDeckInput
{
    readonly IRemoteInput platform;
    readonly DeckSettings settings;
    readonly PhoneGrants grants;
    readonly ILogger<DeckInput> logger;
    readonly DeckInputLocalized l;
    readonly Lock gate = new();
    readonly ClickCounter clicks = new();
    readonly long started = Environment.TickCount64;
    volatile bool enabled;
    bool trusted;

    public DeckInput(IRemoteInput platform, DeckSettings settings, PhoneGrants grants, ILogger<DeckInput> logger, Notcho.Services.Deck.DeckInputLocalized l)
    {
        this.l = l;
        this.platform = platform;
        this.settings = settings;
        this.grants = grants;
        this.logger = logger;
        this.enabled = settings.DeckInputEnabled;
        this.trusted = platform.IsAvailable && platform.IsTrusted;
        settings.Changed += (_, key) =>
        {
            if (key is not nameof(DeckSettings.DeckInputEnabled))
                return;
            this.enabled = settings.DeckInputEnabled;
            this.AccessChanged?.Invoke(this, EventArgs.Empty);
        };
        // A phone given mouse and keyboard, or refused it, in Settings ▸ Paired Devices.
        grants.Changed += (_, _) => this.AccessChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsAvailable => this.platform.IsAvailable;

    public string PageName => this.l.PageName;

    public bool IsTrusted => this.platform.IsAvailable && this.platform.IsTrusted;

    /// <summary>Where the system lets an app control the computer; null where there's nothing to allow.</summary>
    public string? TrustLocation => this.platform.TrustLocation;

    public string System => OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : "linux";

    public event EventHandler? AccessChanged;

    public InputAccess Access(string deviceId)
    {
        if (!this.platform.IsAvailable)
            return InputAccess.Unsupported;
        if (!this.enabled)
            return InputAccess.Off;
        if (!this.IsAllowed(deviceId))
            return InputAccess.NotAllowed;
        return this.platform.IsTrusted ? InputAccess.Allowed : InputAccess.NeedsPermission;
    }

    public string Explain(InputAccess access) => access switch
    {
        InputAccess.Off => this.l.InputOff,
        InputAccess.NotAllowed => this.l.InputNotAllowed,
        InputAccess.NeedsPermission => this.l.InputNeedsPermissionFormat(this.platform.TrustLocation ?? this.l.SystemSettings),
        InputAccess.Unsupported => this.l.InputUnsupported,
        _ => ""
    };

    /// <summary>Whether a paired phone has been given mouse and keyboard (its <see cref="InputGrant"/>).</summary>
    public bool IsAllowed(string deviceId) => this.grants.IsAllowed(deviceId, InputGrant.GrantId);

    public void Allow(string deviceId, bool allow) => this.grants.Allow(deviceId, InputGrant.GrantId, allow);

    /// <summary>Asks the system to let Notcho control the computer.</summary>
    public void RequestTrust() => this.platform.RequestTrust();

    /// <summary>
    /// Notices the system's permission changing: nothing announces it, so this is called every second while
    /// Remote is on, and when Settings is shown.
    /// </summary>
    public void CheckTrust()
    {
        var now = this.IsTrusted;
        if (now == this.trusted)
            return;
        this.trusted = now;
        this.AccessChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Apply(string deviceId, InputCommand command)
    {
        lock (this.gate)
        {
            switch (command)
            {
                case InputCommand.Move move:
                    this.clicks.Moved(move.Dx, move.Dy);
                    this.platform.Move(move.Dx, move.Dy);
                    break;
                case InputCommand.Button button:
                    var count = button.Down ? this.clicks.Down(button.Which, Environment.TickCount64 - this.started) : this.clicks.Up(button.Which);
                    this.platform.Button(button.Which, button.Down, count);
                    break;
                case InputCommand.Wheel wheel:
                    this.platform.Wheel(wheel.Dx, wheel.Dy);
                    break;
                case InputCommand.Key key:
                    this.platform.Key(key.Target, key.Modifiers);
                    break;
                case InputCommand.Text text:
                    this.platform.Text(text.Value);
                    break;
            }
        }
    }

    /// <summary>
    /// Presses a combination for a keystroke key on the deck. These are the computer's own keys, so they need
    /// the system's permission but not the phone switch. Throws, with what to do, when they can't be pressed.
    /// </summary>
    public void Press(KeyCombo combo)
    {
        this.EnsureCanPress();
        var key = InputKeys.Find(combo.Code) ?? throw new InvalidOperationException(this.l.NotAKey);
        this.logger.LogDebug("Pressing {Keys}", combo.Format(OperatingSystem.IsMacOS()));
        lock (this.gate)
            this.platform.Key(key, combo.Modifiers);
    }

    /// <summary>
    /// Presses several combinations one after another, for a jog dial turned a few notches at once. Throws, as
    /// <see cref="Press"/> does, before pressing any when they can't be pressed.
    /// </summary>
    public void Press(IReadOnlyList<KeyCombo> combos)
    {
        this.EnsureCanPress();
        var keys = combos.Select(c => (Combo: c, Key: InputKeys.Find(c.Code) ?? throw new InvalidOperationException(this.l.NotAKey))).ToList();
        lock (this.gate)
        {
            foreach (var (combo, key) in keys)
                this.platform.Key(key, combo.Modifiers);
        }
    }

    /// <summary>
    /// Scrolls whatever is under the pointer, for the deck's scroll dial: positive is down and right. Like the keystroke
    /// keys, it needs the system's permission but not the phone switch.
    /// </summary>
    public void Scroll(double dx, double dy)
    {
        this.EnsureCanPress();
        lock (this.gate)
            this.platform.Wheel(dx, dy);
    }

    /// <summary>Throws, with what to do, when the deck can't press keys or scroll here (asking the system once more).</summary>
    void EnsureCanPress()
    {
        if (!this.platform.IsAvailable)
            throw new InvalidOperationException(this.l.CantPressKeys);
        if (!this.platform.IsTrusted)
        {
            this.platform.RequestTrust();
            throw new InvalidOperationException(this.l.NeedsKeyPermissionFormat(this.platform.TrustLocation ?? this.l.SystemSettings));
        }
    }
}
