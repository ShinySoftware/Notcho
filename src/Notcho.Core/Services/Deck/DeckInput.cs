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
    readonly AppSettings settings;
    readonly ILogger<DeckInput> logger;
    readonly Lock gate = new();
    readonly ClickCounter clicks = new();
    readonly long started = Environment.TickCount64;
    volatile bool enabled;
    volatile IReadOnlySet<string> allowed;
    bool trusted;

    public DeckInput(IRemoteInput platform, AppSettings settings, ILogger<DeckInput> logger)
    {
        this.platform = platform;
        this.settings = settings;
        this.logger = logger;
        this.enabled = settings.DeckInputEnabled;
        this.allowed = settings.DeckInputDevices.ToHashSet();
        this.trusted = platform.IsAvailable && platform.IsTrusted;
        settings.Changed += (_, key) =>
        {
            if (key is not (nameof(AppSettings.DeckInputEnabled) or nameof(AppSettings.DeckInputDevices)))
                return;
            this.enabled = settings.DeckInputEnabled;
            this.allowed = settings.DeckInputDevices.ToHashSet();
            this.AccessChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public bool IsAvailable => this.platform.IsAvailable;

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
        if (!this.allowed.Contains(deviceId))
            return InputAccess.NotAllowed;
        return this.platform.IsTrusted ? InputAccess.Allowed : InputAccess.NeedsPermission;
    }

    public string Explain(InputAccess access) => access switch
    {
        InputAccess.Off => "Mouse and keyboard are off on the computer. Turn them on in Notcho's Settings ▸ Deck.",
        InputAccess.NotAllowed => "This phone hasn't been given the mouse and keyboard. Turn it on for this phone in Notcho's Settings ▸ Deck ▸ Paired phones.",
        InputAccess.NeedsPermission => $"The computer hasn't let Notcho control it yet. Allow Notcho in {this.platform.TrustLocation ?? "the system's settings"}.",
        InputAccess.Unsupported => "This computer can't be driven from a phone yet.",
        _ => ""
    };

    /// <summary>Whether a paired phone has been given mouse and keyboard.</summary>
    public bool IsAllowed(string deviceId) => this.allowed.Contains(deviceId);

    public void Allow(string deviceId, bool allow)
    {
        var devices = this.settings.DeckInputDevices.Where(d => d != deviceId).ToList();
        if (allow)
            devices.Add(deviceId);
        this.settings.DeckInputDevices = devices.ToArray();
    }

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
        if (!this.platform.IsAvailable)
            throw new InvalidOperationException("This computer can't press keys for the deck yet.");
        if (!this.platform.IsTrusted)
        {
            this.platform.RequestTrust();
            throw new InvalidOperationException($"Notcho needs permission to press keys. Allow it in {this.platform.TrustLocation ?? "the system's settings"}, then try again.");
        }
        var key = InputKeys.Find(combo.Code) ?? throw new InvalidOperationException("That isn't a key that can be pressed.");
        this.logger.LogDebug("Pressing {Keys}", combo.Format(OperatingSystem.IsMacOS()));
        lock (this.gate)
            this.platform.Key(key, combo.Modifiers);
    }
}
