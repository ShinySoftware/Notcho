namespace Notcho.Deck.Server;

/// <summary>Whatever owns the deck: the server reads it and presses its keys through this.</summary>
public interface IDeckHost
{
    /// <summary>The deck as the phone draws it, now.</summary>
    DeckView Snapshot();

    /// <summary>Presses a key (or a dial, which runs its press action) for a device.</summary>
    Task<PressResult> PressAsync(string id, string deviceId, CancellationToken cancellationToken);

    /// <summary>Turns a dial to a value, for a device. The host clamps it to the dial's range.</summary>
    Task<PressResult> SetDialAsync(string dialId, double value, string deviceId, CancellationToken cancellationToken);

    /// <summary>
    /// Turns a relative dial (an endless wheel) by some notches, positive clockwise, for a device. Turning an absolute dial
    /// this way does nothing.
    /// </summary>
    Task<PressResult> TurnDialAsync(string dialId, int notches, string deviceId, CancellationToken cancellationToken);

    /// <summary>A key image by the id a face carries; null when there's none.</summary>
    ImageResponse? Image(string imageId);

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

/// <summary>A paired device.</summary>
/// <param name="TokenHash">SHA-256 of its token, hex. The token itself is never kept.</param>
public sealed record DeckDevice(string Id, string Name, DateTimeOffset PairedAt, DateTimeOffset LastSeen, string TokenHash);

/// <summary>Where the paired devices are kept.</summary>
public interface IDeckDeviceStore
{
    IReadOnlyList<DeckDevice> Load();

    void Save(IReadOnlyList<DeckDevice> devices);
}

/// <summary>Devices kept in memory only: for tests.</summary>
public sealed class MemoryDeviceStore : IDeckDeviceStore
{
    IReadOnlyList<DeckDevice> devices = [];

    public IReadOnlyList<DeckDevice> Load() => this.devices;

    public void Save(IReadOnlyList<DeckDevice> devices) => this.devices = devices;
}
