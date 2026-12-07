using CoreGraphics;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Phones' controllers on a Mac, as key presses. macOS has no way for an app to make a game controller: a virtual HID
/// device needs an entitlement Apple grants case by case, and GameController can't be fed from outside. So each player's
/// buttons press the keys its map names (held while the button is), posted to the HID tap as the keyboard itself would,
/// which every emulator and keyboard game takes. Needs the Accessibility permission, as mouse and keyboard from a phone do.
/// </summary>
[Singleton]
sealed class MacVirtualGamepads(IRemoteInput input) : IVirtualGamepads
{
    public VirtualGamepadKind Kind => VirtualGamepadKind.Keys;

    public string? Problem => null;

    public bool NeedsTrust => !input.IsTrusted;

    public void RequestTrust() => input.RequestTrust();

    public string? ProblemLink => null;

    public IVirtualGamepad Create(int player, GamepadKeyMap keys) => new KeyPad(keys);

    /// <summary>One player: the keys its last state held, and the keys to press and let go to reach the next.</summary>
    sealed class KeyPad(GamepadKeyMap keys) : IVirtualGamepad
    {
        readonly CGEventSource source = new(CGEventSourceStateID.HidSystem);
        readonly Lock gate = new();
        GamepadState last = GamepadState.Idle;
        bool disposed;

        public bool CanRumble => false;

        // A keyboard can't rumble.
        public event Action<double, double>? Rumble { add { } remove { } }

        public void Update(GamepadState state)
        {
            lock (this.gate)
            {
                if (this.disposed)
                    return;
                foreach (var (key, down) in keys.Changes(this.last, state))
                {
                    using var e = new CGEvent(this.source, key.Mac, down);
                    CGEvent.Post(e, CGEventTapLocation.HID);
                }
                this.last = state;
            }
        }

        /// <summary>Lets go of every key still held: a phone that drops mid-jump mustn't leave the key down.</summary>
        public void Dispose()
        {
            this.Update(GamepadState.Idle);
            lock (this.gate)
                this.disposed = true;
            this.source.Dispose();
        }
    }
}
