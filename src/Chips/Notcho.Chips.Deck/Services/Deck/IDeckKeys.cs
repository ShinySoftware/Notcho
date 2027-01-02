using Notcho.Deck;
using Notcho.Deck.Modules;

namespace Notcho.Services.Deck;

/// <summary>
/// Whatever owns the deck, as the keys module (<see cref="KeysModule"/>) reads it and presses its keys for the phones:
/// <see cref="DeckService"/>, or the tests' fake.
/// </summary>
public interface IDeckKeys
{
    /// <summary>The deck as the phone draws it, now.</summary>
    DeckView Snapshot();

    /// <summary>Presses a key (or a dial, which runs its press action) for a device.</summary>
    Task<PressResult> PressAsync(string id, string deviceId, CancellationToken cancellationToken);

    /// <summary>
    /// A held key went down for a device, <paramref name="holder"/> (its connection) keeping it until
    /// <see cref="KeyUpAsync"/>. A key that isn't held is pressed, a tap.
    /// </summary>
    Task<PressResult> KeyDownAsync(string id, string deviceId, string holder, CancellationToken cancellationToken);

    /// <summary>A held key was let go by <paramref name="holder"/>, or it's <paramref name="lost"/> (called off: the phone went quiet).</summary>
    Task KeyUpAsync(string id, string holder, bool lost);

    /// <summary>Turns a dial to a value, for a device. The host clamps it to the dial's range.</summary>
    Task<PressResult> SetDialAsync(string dialId, double value, string deviceId, CancellationToken cancellationToken);

    /// <summary>
    /// Turns a relative dial (an endless wheel) by some notches, positive clockwise, for a device. Turning an absolute dial
    /// this way does nothing.
    /// </summary>
    Task<PressResult> TurnDialAsync(string dialId, int notches, string deviceId, CancellationToken cancellationToken);

    /// <summary>A key image by the id a face carries, its bytes and type; null when there's none.</summary>
    DeckFile? Image(string imageId);

    /// <summary>Something the phones should hear about. May be raised on any thread.</summary>
    event EventHandler<DeckHostEvent>? Changed;
}

public enum PressStatus
{
    Ok,
    NotFound,
    Disabled,
    Failed
}

public sealed record PressResult(PressStatus Status, string? Message = null)
{
    public static readonly PressResult Ok = new(PressStatus.Ok);
    /// <summary>No message: the server says so in the phone's language.</summary>
    public static readonly PressResult NotFound = new(PressStatus.NotFound);
}

/// <summary>A change for the phones: exactly one of a state change, a dial change, or the layout changing.</summary>
public sealed record DeckHostEvent(StateEvent? State = null, DialEvent? Dial = null, bool Layout = false)
{
    public static readonly DeckHostEvent LayoutChanged = new(Layout: true);
}

